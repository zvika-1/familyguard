using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using FamilyGuard.Core;
namespace FamilyGuard.Service;

/// <summary>
/// סינון האתרים ב-Windows: כלל שמפנה את כל שאלות ה-DNS לשרת הקטן שבתוך השירות (DnsFilter), וחסימת הדרכים שעוקפות אותו.
/// הגדרות כרטיסי הרשת לא משתנות. הכלל קיים רק כשילד עם סינון מחובר, ונמחק ביציאה, בעצירת השירות ובהסרה.
/// </summary>
class SiteGuard(Action<string> log)
{
    const string Nrpt = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig", RuleId = "{8C1F6A52-FA3D-4B0E-9E43-FA3117C0A2D1}";
    const string Undo = @"SOFTWARE\FamilyGuard\Undo";
    readonly object _lock = new();
    readonly Dictionary<string, SiteRules> _rules = new(StringComparer.OrdinalIgnoreCase);
    volatile SiteRules[] _now = []; volatile IPEndPoint[] _servers = [];
    readonly ConcurrentQueue<SiteHit> _hits = new(); readonly ConcurrentDictionary<string, long> _seen = new();
    DnsFilter? _dns; SiteLists? _big; bool _on; volatile string? _problem; int _checks;
    public string? Problem => _on ? _problem : null;
    public NetworkInfo? Network { get; private set; }

    public void Set(string user, SiteRules? rules)
    {
        lock (_lock)
        {
            if (rules is null) _rules.Remove(user); else { Start(); _rules[user] = rules; }
            _now = [.. _rules.Values];
            if (_now.Length == 0) { if (_on) { RemoveRule(); _on = false; _problem = null; } }
            else if (!_on) { AddRule(); BrowserPolicies(); _on = true; Check(); }
            DnsFlushResolverCache();                    // כדי שהכללים החדשים יחולו מיד
        }
    }

    public IReadOnlyList<SiteHit> Take() { var l = new List<SiteHit>(); while (_hits.TryDequeue(out var h)) l.Add(h); return l; }

    void Start()
    {
        if (_dns is not null) return;
        if (_big is null)
        {
            var f = Path.Combine(AppContext.BaseDirectory, "sites.bin");
            if (File.Exists(f)) { _big = new(File.ReadAllBytes(f)); log($"סינון אתרים: {_big.Count:N0} אתרים ברשימות"); } else log("סינון אתרים: הקובץ sites.bin חסר, ופועלות רק הרשימות הקצרות");
        }
        FindServers();
        var d = new DnsFilter(() => _servers, Decide, log);
        try { d.Start(IPAddress.Loopback, 53); }
        catch (SocketException e) { throw new IOException("תוכנה אחרת במחשב תופסת את יציאה 53: " + e.SocketErrorCode, e); }
        _dns = d;
    }

    SiteAnswer Decide(string host, bool count)
    {
        var rules = _now; string? why = null, target = null;
        foreach (var r in rules) { why ??= r.Block(host, _big); target ??= r.Redirect(host); }
        if (count)
            foreach (var r in rules)
            {
                var reason = r.Block(host, _big);
                // ברשימה לבנה נחסמים גם עשרות שרתים שהדף טוען לבד, ולכן רושמים רק מה שנראה כמו אתר
                var site = Topics.Visited(host) ?? (reason is not null && !r.Only ? Topics.Site(host) : null);
                if (site is null) continue;
                long now = Environment.TickCount64; var key = r.UserId + "|" + site + (reason is null ? "" : "|x");
                if (_seen.TryGetValue(key, out var t) && now - t < 60_000) continue;
                if (_seen.Count > 5000) _seen.Clear();
                _seen[key] = now; _hits.Enqueue(new(r.UserId, site, reason));
            }
        return why is not null ? SiteAnswer.Block : target is not null ? new(SiteAction.Redirect, target) : SiteAnswer.Allow;
    }

    /// <summary>שרתי השמות של הרשת עצמה: אליהם מעבירים כל שאלה מותרת.</summary>
    void FindServers()
    {
        try
        {
            _servers = [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Count > 0).SelectMany(p => p.DnsAddresses)
                .Where(a => !IPAddress.IsLoopback(a) && !a.IsIPv6SiteLocal && !a.Equals(IPAddress.Any)).OrderBy(a => a.AddressFamily == AddressFamily.InterNetworkV6).Distinct().Select(a => new IPEndPoint(a, 53))];
        }
        catch (NetworkInformationException e) { log("שרתי DNS: " + e.Message); }
    }

    // ---------- בדיקה שהכול באמת פועל ----------

    /// <summary>שואל את Windows שם שרק השרת שלנו מכיר.</summary>
    void Check()
    {
        int id = Interlocked.Increment(ref _checks);
        _ = Task.Run(async () =>
        {
            for (int i = 0; id == _checks && _on; i++)
            {
                bool ok = false;
                try { DnsFlushResolverCacheEntry_W(DnsFilter.CheckName); using var t = new CancellationTokenSource(3000); ok = (await Dns.GetHostAddressesAsync(DnsFilter.CheckName, AddressFamily.InterNetwork, t.Token)).Contains(DnsFilter.CheckAddress); }
                catch (Exception e) when (e is SocketException or OperationCanceledException) { }
                if (id != _checks || !_on) return;
                if (ok) { if (_problem is not null || i == 0) log("סינון האתרים פועל"); _problem = null; i = 5; }
                else if (i >= 5 && _problem is null) log("סינון אתרים: " + (_problem = "Windows לא מעביר את הבקשות לסינון. נסו להפעיל מחדש את המחשב"));
                await Task.Delay(ok ? 60_000 : i < 5 ? 1000 : 15_000);
            }
        });
    }

    // ---------- הרשת, וזיהוי נטפרי ורימון ----------

    public async Task Watch(CancellationToken stop)
    {
        var wake = new SemaphoreSlim(1, 1); void Changed(object? s, EventArgs e) { FindServers(); if (wake.CurrentCount == 0) try { wake.Release(); } catch (SemaphoreFullException) { } }
        NetworkChange.NetworkAddressChanged += Changed; string last = "";
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await wake.WaitAsync(TimeSpan.FromMinutes(20), stop); await Task.Delay(2000, stop); FindServers();
                var (id, name) = Current();
                if (id is null) { Network = null; continue; }
                // רשת חדשה: עד שהזיהוי מסתיים מסננים הכול
                if (Network?.Id != id) Network = new(id, name, "");
                var found = await Detect(stop); if (Current().Id != id) continue;
                Network = new(id, name, found);
                if (last != name + found) { last = name + found; log($"רשת: {name}. סינון שזוהה: {(found == "" ? "אין" : Providers.Name(found))}"); }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { log("רשת: " + e); }
        }
        NetworkChange.NetworkAddressChanged -= Changed;
    }

    static (string? Id, string Name) Current()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var gate = n.GetIPProperties().GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            if (gate is null) continue;
            var mac = new byte[6]; int len = 6;
            if (SendARP(BitConverter.ToInt32(gate.GetAddressBytes()), 0, mac, ref len) != 0 || len != 6 || mac.All(b => b == 0)) continue;
            return (Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("fg-net:" + Convert.ToHexString(mac))))[..16].ToLowerInvariant(), NetworkName() ?? n.Name);
        }
        return (null, "");
    }

    /// <summary>השם ש-Windows מציג, בדרך כלל שם ה-WiFi.</summary>
    static string? NetworkName()
    {
        try
        {
            dynamic m = Activator.CreateInstance(Type.GetTypeFromCLSID(new("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), true)!)!;
            foreach (dynamic n in m.GetNetworks(1)) return (string)n.GetName();
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException) { }
        return null;
    }

    /// <summary>
    /// נטפרי, רימון ודומיהם חותמים מחדש על אתרים מאובטחים. פותחים חיבור לאתר מוכר ובודקים מי חתם.
    /// סומכים על זה רק אם המחשב סומך על החותם, כלומר מנהל המחשב התקין את התעודה: ילד לא יכול לזייף את זה.
    /// </summary>
    async Task<string> Detect(CancellationToken stop)
    {
        foreach (var host in new[] { "www.google.com", "www.wikipedia.org" })
            try
            {
                using var t = CancellationTokenSource.CreateLinkedTokenSource(stop); t.CancelAfter(8000);
                using var c = new TcpClient(); await c.ConnectAsync(host, 443, t.Token);
                var who = "";
                await using var s = new SslStream(c.GetStream(), false, (_, cert, chain, errors) =>
                {
                    if (errors == SslPolicyErrors.None) who = string.Join('\n', new[] { cert?.Issuer }.Concat(chain?.ChainElements.Select(x => x.Certificate.Subject) ?? []));
                    return true;                        // לא שולחים כלום בחיבור הזה, רק קוראים את החתימה
                });
                await s.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, t.Token);
                if (Providers.FromCertificate(who) is { Length: > 0 } p) return p;
            }
            catch (Exception e) when (e is SocketException or IOException or System.Security.Authentication.AuthenticationException || (e is OperationCanceledException && !stop.IsCancellationRequested)) { }
        return "";
    }

    // ---------- שינויים ב-Windows, וביטולם ----------

    static void AddRule()
    {
        using var k = Registry.LocalMachine.CreateSubKey($@"{Nrpt}\{RuleId}");
        k.SetValue("Name", new[] { "." }, RegistryValueKind.MultiString); k.SetValue("GenericDNSServers", "127.0.0.1"); k.SetValue("ConfigOptions", 8, RegistryValueKind.DWord);
        k.SetValue("Version", 2, RegistryValueKind.DWord); k.SetValue("IPSECCARestriction", ""); k.SetValue("Comment", "Family Guard"); k.SetValue("DisplayName", "Family Guard");
        k.Flush(); Reload();
    }
    static void RemoveRule()
    {
        using (var k = Registry.LocalMachine.OpenSubKey(Nrpt, true)) k?.DeleteSubKeyTree(RuleId, false);
        Reload(); DnsFlushResolverCache();
    }

    /// <summary>Windows מחזיק את הכללים בזיכרון. מבקשים משירות ה-DNS שלו לקרוא אותם שוב, אחרת כלל שנמחק ממשיך להפנות לשרת שכבר לא קיים.</summary>
    static void Reload()
    {
        var m = OpenSCManagerW(null, null, 1); if (m == 0) return;
        try
        {
            var s = OpenServiceW(m, "Dnscache", 0x40); if (s == 0) return;      // SERVICE_PAUSE_CONTINUE
            try { ControlService(s, 6, new int[7]); } finally { CloseServiceHandle(s); }    // SERVICE_CONTROL_PARAMCHANGE
        }
        finally { CloseServiceHandle(m); }
    }

    static readonly (string Key, string Name, object Value)[] Browsers =
    [
        .. new[] { @"Google\Chrome", @"Microsoft\Edge", @"BraveSoftware\Brave", "Chromium" }.SelectMany(b => new (string, string, object)[] { ($@"SOFTWARE\Policies\{b}", "DnsOverHttpsMode", "off"), ($@"SOFTWARE\Policies\{b}", "BuiltInDnsClientEnabled", 0) }),
        (@"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS", "Enabled", 0), (@"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS", "Locked", 1)
    ];

    /// <summary>דפדפנים לא ישתמשו ב-DNS מוצפן משלהם. מה שהיה קודם נשמר בצד.</summary>
    static void BrowserPolicies()
    {
        using var undo = Registry.LocalMachine.CreateSubKey(Undo);
        foreach (var (key, name, value) in Browsers)
        {
            var id = key + "|" + name; if (undo.GetValue(id) is not null) continue;
            using var k = Registry.LocalMachine.CreateSubKey(key);
            undo.SetValue(id, k.GetValue(name) switch { null => "", int i => "d:" + i, var o => "s:" + o });
            k.SetValue(name, value);
        }
    }

    public static void UndoAll()
    {
        RemoveRule();
        using (var undo = Registry.LocalMachine.OpenSubKey(Undo))
            foreach (var id in undo?.GetValueNames() ?? [])
            {
                var p = id.Split('|'); var old = (string)undo!.GetValue(id)!;
                using var k = Registry.LocalMachine.OpenSubKey(p[0], true); if (k is null || p.Length != 2) continue;
                if (old == "") k.DeleteValue(p[1], false); else k.SetValue(p[1], old[0] == 'd' ? int.Parse(old[2..]) : old[2..]);
                if (k.ValueCount == 0 && k.SubKeyCount == 0) { k.Close(); Registry.LocalMachine.DeleteSubKey(p[0], false); }
            }
        Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\FamilyGuard", false);
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern nint OpenSCManagerW(string? machine, string? db, int access);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] static extern nint OpenServiceW(nint manager, string name, int access);
    [DllImport("advapi32")] static extern bool ControlService(nint service, int control, [Out] int[] status);
    [DllImport("advapi32")] static extern bool CloseServiceHandle(nint h);
    [DllImport("dnsapi")] static extern bool DnsFlushResolverCache();
    [DllImport("dnsapi", CharSet = CharSet.Unicode)] static extern bool DnsFlushResolverCacheEntry_W(string name);
    [DllImport("iphlpapi")] static extern int SendARP(int dest, int src, byte[] mac, ref int len);
}
