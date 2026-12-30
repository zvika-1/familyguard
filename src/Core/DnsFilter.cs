using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
namespace FamilyGuard.Core;

public enum SiteAction { Allow, Block, Redirect }
public record SiteAnswer(SiteAction Action, string? Target = null) { public static readonly SiteAnswer Allow = new(SiteAction.Allow), Block = new(SiteAction.Block); }

/// <summary>
/// שרת שמות קטן בתוך המחשב. כל תוכנה שואלת אותו "מה הכתובת של האתר", והוא עונה, חוסם או מפנה לגרסה הבטוחה.
/// הוא רואה רק את שם האתר, ולא את הדף או את התוכן.
/// </summary>
public sealed class DnsFilter(Func<IReadOnlyList<IPEndPoint>> upstream, Func<string, bool, SiteAnswer> decide, Action<string> log) : IDisposable
{
    /// <summary>שם פנימי לבדיקה ש-Windows באמת מעביר לכאן את השאלות.</summary>
    public const string CheckName = "check.familyguard.internal";
    public static readonly IPAddress CheckAddress = IPAddress.Parse("127.0.0.77");
    const int A = 1, Aaaa = 28, Svcb = 64, Https = 65, MaxTtl = 60;
    Socket? _udp; TcpListener? _tcp; readonly CancellationTokenSource _stop = new(); readonly SemaphoreSlim _load = new(256, 256);
    public int Port { get; private set; }

    public void Start(IPAddress address, int port)
    {
        var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            if (OperatingSystem.IsWindows()) udp.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null);      // לא נופלים כשמי ששאל כבר נסגר
            udp.Bind(new IPEndPoint(address, port)); Port = ((IPEndPoint)udp.LocalEndPoint!).Port;
            _tcp = new TcpListener(address, Port); _tcp.Start();
        }
        catch { udp.Dispose(); _tcp?.Dispose(); _tcp = null; throw; }
        _udp = udp;
        _ = Task.Run(UdpLoop); _ = Task.Run(TcpLoop);
    }

    async Task UdpLoop()
    {
        var buf = new byte[4096];
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var r = await _udp!.ReceiveFromAsync(buf, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), _stop.Token);
                var q = buf.AsSpan(0, r.ReceivedBytes).ToArray();
                if (!await _load.WaitAsync(0)) continue;                    // עומס חריג: Windows ישאל שוב
                _ = Task.Run(async () => { try { if (await Answer(q, false) is { } a) await _udp.SendToAsync(a, SocketFlags.None, r.RemoteEndPoint); } catch (Exception e) { Quiet(e); } finally { _load.Release(); } });
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { }
        }
    }

    async Task TcpLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _tcp!.AcceptTcpClientAsync(_stop.Token); } catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; } catch (SocketException) { continue; }
            if (!await _load.WaitAsync(0)) { c.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try
                {
                    using (c)
                    {
                        using var t = new CancellationTokenSource(TimeSpan.FromSeconds(10)); var s = c.GetStream();
                        if (await Answer(await ReadTcp(s, t.Token), true) is { } a) await WriteTcp(s, a, t.Token);
                    }
                }
                catch (Exception e) { Quiet(e); }
                finally { _load.Release(); }
            });
        }
    }

    void Quiet(Exception e) { if (e is not (SocketException or IOException or OperationCanceledException or ObjectDisposedException)) log("dns: " + e); }

    static async Task<byte[]> ReadTcp(NetworkStream s, CancellationToken ct)
    {
        var n = new byte[2]; await s.ReadExactlyAsync(n, ct);
        var b = new byte[BinaryPrimitives.ReadUInt16BigEndian(n)]; await s.ReadExactlyAsync(b, ct); return b;
    }
    static async Task WriteTcp(NetworkStream s, byte[] b, CancellationToken ct)
    {
        var all = new byte[b.Length + 2]; BinaryPrimitives.WriteUInt16BigEndian(all, (ushort)b.Length); b.CopyTo(all, 2); await s.WriteAsync(all, ct);
    }

    // ---------- תשובה ----------

    async Task<byte[]?> Answer(byte[] q, bool tcp)
    {
        if (q.Length < 12 || (q[2] & 0x80) != 0) return null;
        int end = 12; string host; int type;
        try
        {
            if ((q[2] & 0x78) != 0 || U16(q, 4) != 1) return Reply(q, 12, 4, []);           // לא שאלה רגילה
            host = Name(q, ref end).ToLowerInvariant(); type = U16(q, end); end += 4;
            if (end > q.Length) return null;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or InvalidDataException or ArgumentException) { return Reply(q, 12, 1, []); }

        if (host == CheckName) return Reply(q, end, 0, type == A ? [(A, CheckAddress.GetAddressBytes())] : []);
        var d = host.Contains('.') ? decide(host, type is A) : SiteAnswer.Allow;
        if (d.Action == SiteAction.Block)
            return Reply(q, end, 0, type switch { A => [(A, new byte[4])], Aaaa => [(Aaaa, new byte[16])], _ => [] }, 5);
        if (d is { Action: SiteAction.Redirect, Target: { } target })
        {
            if (type is Https or Svcb) return Reply(q, end, 0, []);                          // אחרת הדפדפן היה מקבל משם את הכתובת הרגילה
            if (type is A or Aaaa)
            {
                var r = await Ask(Query(target, type), false);
                if (r is null || (r[3] & 15) != 0) return Reply(q, end, 2, []);              // עדיף בלי תשובה מאשר חיפוש לא בטוח
                return Reply(q, end, 0, Addresses(r, type));
            }
        }
        var a = await Ask(q, tcp);
        if (a is null) return Reply(q, end, 2, []);
        try { ShortTtl(a); } catch (Exception e) when (e is IndexOutOfRangeException or InvalidDataException) { return Reply(q, end, 2, []); }
        return a;
    }

    async Task<byte[]?> Ask(byte[] q, bool tcp)
    {
        var servers = upstream();
        for (int round = 0; round < 2; round++)
            foreach (var s in servers.Take(4))
            {
                try
                {
                    using var t = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token); t.CancelAfter(TimeSpan.FromMilliseconds(tcp ? 4000 : 1500));
                    if (tcp)
                    {
                        using var c = new TcpClient(s.AddressFamily); await c.ConnectAsync(s, t.Token); var st = c.GetStream();
                        await WriteTcp(st, q, t.Token); return await ReadTcp(st, t.Token);
                    }
                    using var u = new Socket(s.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                    await u.ConnectAsync(s, t.Token); await u.SendAsync(q, SocketFlags.None, t.Token);
                    var buf = new byte[4096];
                    while (true)
                    {
                        int n = await u.ReceiveAsync(buf, SocketFlags.None, t.Token);
                        if (n >= 12 && buf[0] == q[0] && buf[1] == q[1] && (buf[2] & 0x80) != 0) return buf[..n];
                    }
                }
                catch (Exception e) when (e is SocketException or IOException || (e is OperationCanceledException && !_stop.IsCancellationRequested)) { }
            }
        return null;
    }

    // ---------- המבנה של הודעות DNS ----------

    static int U16(byte[] b, int i) => b[i] << 8 | b[i + 1];

    static string Name(byte[] b, ref int i)
    {
        var s = new StringBuilder();
        while (b[i] is var n && n != 0)
        {
            if (n > 63) throw new InvalidDataException();                                   // קיצורים אסורים בשאלה
            if (s.Length > 0) s.Append('.');
            for (int k = 1; k <= n; k++) s.Append((char)b[i + k]);
            if (s.Length > 255) throw new InvalidDataException();
            i += n + 1;
        }
        i++; return s.ToString();
    }

    static int Skip(byte[] b, int i)
    {
        while (true)
        {
            int n = b[i];
            if (n == 0) return i + 1;
            if (n >= 192) return i + 2;
            i += n + 1;
        }
    }

    static byte[] Query(string host, int type)
    {
        var m = new List<byte>(); var id = Random.Shared.Next(65536);
        m.AddRange([(byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (var l in host.Split('.')) { m.Add((byte)l.Length); m.AddRange(Encoding.ASCII.GetBytes(l)); }
        m.AddRange([0, (byte)(type >> 8), (byte)type, 0, 1]); return [.. m];
    }

    /// <summary>תשובה לשאלה q שנגמרת במקום end.</summary>
    static byte[] Reply(byte[] q, int end, int code, List<(int Type, byte[] Data)> answers, int ttl = MaxTtl)
    {
        var m = new List<byte>(q[..end]);
        m[2] = (byte)(0x80 | (q[2] & 0x79)); m[3] = (byte)(0x80 | code);
        if (end == 12) m[4] = m[5] = 0;
        m[6] = 0; m[7] = (byte)answers.Count; m[8] = m[9] = m[10] = m[11] = 0;
        foreach (var (t, d) in answers) { m.AddRange([0xC0, 12, 0, (byte)t, 0, 1, 0, 0, 0, (byte)ttl, 0, (byte)d.Length]); m.AddRange(d); }
        return [.. m];
    }

    static IEnumerable<(int Type, int Ttl, int Data, int Length)> Records(byte[] b)
    {
        int i = 12, n = U16(b, 6) + U16(b, 8) + U16(b, 10);
        for (int k = U16(b, 4); k > 0; k--) i = Skip(b, i) + 4;
        for (; n > 0; n--) { i = Skip(b, i); int len = U16(b, i + 8); yield return (U16(b, i), i + 4, i + 10, len); i += 10 + len; }
    }

    static List<(int, byte[])> Addresses(byte[] b, int type)
    {
        try { return Records(b).Take(U16(b, 6)).Where(r => r.Type == type && r.Length == (type == A ? 4 : 16)).Take(8).Select(r => (type, b[r.Data..(r.Data + r.Length)])).ToList(); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException) { return []; }
    }

    /// <summary>המחשב זוכר תשובה עד דקה, כדי ששינוי של ההורים ישפיע מהר.</summary>
    static void ShortTtl(byte[] b)
    {
        if ((b[2] & 2) != 0) return;                                                        // קטועה: ישאלו שוב ב-TCP
        foreach (var r in Records(b))
            if (r.Type != 41 && BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(r.Ttl)) > MaxTtl) BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(r.Ttl), MaxTtl);
    }

    public void Dispose() { _stop.Cancel(); _udp?.Dispose(); _tcp?.Dispose(); }
}
