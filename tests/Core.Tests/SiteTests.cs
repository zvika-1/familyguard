using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FamilyGuard.Core;

public class SiteTests
{
    static readonly Decision Ok = new(true, "", null, true, false);
    static SiteLists Big(params string[] adult)
    {
        var h = adult.Select(a => SHA256.HashData(Encoding.ASCII.GetBytes(a))[..5]).OrderBy(Convert.ToHexString, StringComparer.Ordinal).ToList();
        return new([.. "FGL1"u8, 5, .. "adult"u8, 0, 0, 0, (byte)h.Count, .. h.SelectMany(x => x)]);
    }
    static UserPolicy P(SiteMode m = SiteMode.Filter, params string[] topics) => new() { Sites = m, BlockedTopics = [.. topics], SafeSearch = false, SafeYoutube = false };
    static SiteRules R(UserPolicy p, Decision? d = null, bool filtered = false, params string[] granted) => SiteRules.For(p, d ?? Ok, granted, filtered)!;

    [Theory]
    [InlineData("https://www.Example.com/a?b=1", "example.com")] [InlineData("http://user@x.co.il:8080/", "x.co.il")] [InlineData(" *.games.com ", "games.com")] [InlineData("www.com", "www.com")]
    [InlineData("דוגמה.co.il", "xn--8dbccy4c.co.il")] [InlineData("hello", null)] [InlineData("", null)] [InlineData("1.2.3.4", null)] [InlineData("a b.com", null)] [InlineData("-x.com", null)]
    public void Clean(string text, string? site) { if (site?.StartsWith("xn--") == true) Assert.StartsWith("xn--", Topics.Clean(text)); else Assert.Equal(site, Topics.Clean(text)); }

    [Fact] public void ParentListsBeatTopicsAndMoreExactRuleWins()
    {
        var p = P(SiteMode.Filter, "games", "adult"); p.AllowedSites = ["chess.com", "good.bad.com"]; p.BlockedSites = ["bad.com"]; var r = R(p); var big = Big("evil.example");
        Assert.Null(r.Block("www.chess.com", big)); Assert.Equal("משחקים", r.Block("www.roblox.com", big)); Assert.NotNull(r.Block("a.bad.com", big)); Assert.Null(r.Block("x.good.bad.com", big));
        Assert.Equal("תוכן למבוגרים", r.Block("cdn.evil.example", big)); Assert.Null(r.Block("notevil.example", big)); Assert.Null(r.Block("example", big)); Assert.Null(r.Block("wikipedia.org", big));
        Assert.Null(r.Block("youtube.com", big)); Assert.NotNull(r.Block("dns.google", big)); Assert.NotNull(r.Block("use-application-dns.net", big));
        Assert.Null(R(p, null, false, "roblox.com").Block("t.rbxcdn.com", big));                      // אישור פותח גם את השרתים שהאתר צריך
        Assert.Null(R(p, Ok with { Paused = true }).Block("roblox.com", big));
        Assert.NotEqual(r.Key, R(p, null, false, "a.com").Key); Assert.Equal(r.Key, R(p).Key);
    }

    [Fact] public void WhiteListOpensOnlyItsSites()
    {
        var p = P(SiteMode.Only); p.AllowedSites = ["youtube.com"]; var r = R(p);
        Assert.Null(r.Block("rr1.googlevideo.com", null)); Assert.Null(r.Block("d1.cloudfront.net", null)); Assert.Null(r.Block("ctldl.windowsupdate.com", null)); Assert.NotNull(r.Block("ynet.co.il", null));
    }

    [Fact] public void OffMeansOff_AndGrantOnBlockedInternetOpensOneSite()
    {
        var p = P(SiteMode.Off, "games"); Assert.Null(SiteRules.For(p, Ok, [], false)); Assert.Null(SiteRules.For(P(), Ok with { Internet = false }, [], false));
        p.AllowedSites = ["ynet.co.il"]; var r = R(p, Ok with { Internet = false, SitesOnly = true }, false, "wikipedia.org");
        Assert.Null(r.Block("upload.wikimedia.org", null)); Assert.NotNull(r.Block("ynet.co.il", null));
    }

    [Fact] public void FilteredNetworkDropsOnlyWhatTheProviderDoes()
    {
        var p = P(SiteMode.Filter, "adult", "games"); p.SafeSearch = p.SafeYoutube = true; p.BlockedSites = ["x.com"]; var a = R(p); var b = R(p, null, true);
        Assert.NotNull(a.Block("pornhub.com", null)); Assert.Null(b.Block("pornhub.com", null)); Assert.NotNull(b.Block("roblox.com", null)); Assert.NotNull(b.Block("x.com", null));
        Assert.Equal("forcesafesearch.google.com", a.Redirect("www.google.co.il")); Assert.Null(b.Redirect("www.google.co.il")); Assert.Null(a.Redirect("mail.google.com")); Assert.Null(a.Redirect("google.com.evil.com"));
        Assert.Equal("strict.bing.com", a.Redirect("www.bing.com")); Assert.Equal("restrict.youtube.com", a.Redirect("www.youtube.com")); Assert.NotNull(a.Block("yandex.com", null)); Assert.Null(b.Block("yandex.com", null));
    }

    [Fact] public void ReportShowsSitesNotServers()
    {
        Assert.Equal("wikipedia.org", Topics.Visited("he.wikipedia.org")); Assert.Equal("ynet.co.il", Topics.Visited("www.ynet.co.il")); Assert.Equal("mail.google.com", Topics.Visited("mail.google.com"));
        foreach (var h in new[] { "ads.g.doubleclick.net", "cdn.example.com", "www.googletagmanager.com", "fonts.gstatic.com", "router" }) Assert.Null(Topics.Visited(h));
    }

    [Theory] [InlineData("CN=NetFree Sign, O=NetFree", "netfree")] [InlineData("CN=Netspark CA", "rimon")] [InlineData("CN=Etrog Root", "etrog")] [InlineData("CN=WE2, O=Google Trust Services", "")]
    public void Provider(string issuer, string id) => Assert.Equal(id, Providers.FromCertificate(issuer));

    // ---------- שרת השמות, על יציאה זמנית ----------

    static byte[] Q(string host, int type) { var m = new List<byte> { 0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }; foreach (var l in host.Split('.')) { m.Add((byte)l.Length); m.AddRange(Encoding.ASCII.GetBytes(l)); } m.AddRange([0, 0, (byte)type, 0, 1]); return [.. m]; }
    static async Task<byte[]> Udp(int port, byte[] q) { using var u = new UdpClient(); u.Connect(IPAddress.Loopback, port); await u.SendAsync(q); using var t = new CancellationTokenSource(8000); return (await u.ReceiveAsync(t.Token)).Buffer; }
    static async Task<byte[]> Tcp(int port, byte[] q)
    {
        using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, port); var s = c.GetStream(); await s.WriteAsync(new byte[] { 0, (byte)q.Length }.Concat(q).ToArray());
        var n = new byte[2]; await s.ReadExactlyAsync(n); var b = new byte[n[0] << 8 | n[1]]; await s.ReadExactlyAsync(b); return b;
    }

    /// <summary>אותו מספר יציאה צריך להיות פנוי גם ב-UDP וגם ב-TCP. תפוס? מנסים מספר אחר.</summary>
    static T AnyPort<T>(Func<T> open) { for (int i = 0; ; i++) try { return open(); } catch (SocketException) when (i < 100) { } }

    /// <summary>שרת מדומה: עונה 9.9.9.N, כאשר N הוא אורך השם, לשעה שלמה.</summary>
    static (UdpClient, TcpListener) FakeUpstream(List<string> asked)
    {
        var (u, l) = AnyPort(() => { var x = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); var y = new TcpListener(IPAddress.Loopback, ((IPEndPoint)x.Client.LocalEndPoint!).Port); try { y.Start(); } catch { x.Dispose(); throw; } return (x, y); });
        byte[] Reply(byte[] q)
        {
            var name = ""; for (int i = 12; q[i] != 0; i += q[i] + 1) name += (name == "" ? "" : ".") + Encoding.ASCII.GetString(q, i + 1, q[i]);
            lock (asked) asked.Add(name);
            var r = q.ToList(); r[2] = 0x81; r[3] = 0x80; r[7] = 1; r.AddRange([0xC0, 12, 0, 1, 0, 1, 0, 0, 14, 16, 0, 4, 9, 9, 9, (byte)name.Length]); return [.. r];
        }
        _ = Task.Run(async () => { while (true) { var r = await u.ReceiveAsync(); await u.SendAsync(Reply(r.Buffer), r.RemoteEndPoint); } });
        _ = Task.Run(async () => { while (true) { using var c = await l.AcceptTcpClientAsync(); var s = c.GetStream(); var n = new byte[2]; await s.ReadExactlyAsync(n); var b = new byte[n[0] << 8 | n[1]]; await s.ReadExactlyAsync(b); var a = Reply(b); await s.WriteAsync(new byte[] { 0, (byte)a.Length }.Concat(a).ToArray()); } });
        return (u, l);
    }

    [Fact] public async Task DnsServer_AllowsBlocksAndRedirects()
    {
        var asked = new List<string>(); var (up, upTcp) = FakeUpstream(asked); var at = (IPEndPoint)up.Client.LocalEndPoint!; var dead = new IPEndPoint(IPAddress.Loopback, 1);
        using var dns = new DnsFilter(() => [dead, at], (h, _) => h == "bad.com" ? SiteAnswer.Block : h == "www.google.com" ? new(SiteAction.Redirect, "safe.example") : SiteAnswer.Allow, _ => { });
        AnyPort(() => { dns.Start(IPAddress.Loopback, 0); return 0; }); int p = dns.Port;
        foreach (var ask in new Func<int, byte[], Task<byte[]>>[] { Udp, Tcp })
        {
            var a = await ask(p, Q("good.com", 1)); Assert.Equal([0x12, 0x34], a[..2]); Assert.Equal([9, 9, 9, 8], a[^4..]); Assert.Equal([0, 0, 0, 60], a[^10..^6]);   // שעה קוצרה לדקה
            a = await ask(p, Q("Bad.Com", 1)); Assert.Equal([0, 0, 0, 0], a[^4..]); Assert.Equal(1, a[7]); Assert.Equal(0, a[3] & 15);
            a = await ask(p, Q("www.google.com", 1)); Assert.Equal([9, 9, 9, 12], a[^4..]); a = await ask(p, Q("www.google.com", 65)); Assert.Equal(0, a[7]);
            a = await ask(p, Q(DnsFilter.CheckName, 1)); Assert.Equal(DnsFilter.CheckAddress.GetAddressBytes(), a[^4..]);
        }
        Assert.DoesNotContain("Bad.Com", asked); Assert.DoesNotContain("www.google.com", asked); Assert.Contains("safe.example", asked);
        foreach (var junk in new byte[][] { [1], [0, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 200, 1], [0, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 60], new byte[600] }) { using var u = new UdpClient(); await u.SendAsync(junk, new IPEndPoint(IPAddress.Loopback, p)); }
        Assert.Equal([9, 9, 9, 8], (await Udp(p, Q("good.com", 1)))[^4..]);                            // זבל לא מפיל את השרת
        up.Dispose(); upTcp.Stop();
    }

    [Fact] public async Task DnsServer_NoNetworkMeansErrorNotOpen()
    {
        using var dns = new DnsFilter(() => [], (_, _) => new(SiteAction.Redirect, "x.y"), _ => { }); AnyPort(() => { dns.Start(IPAddress.Loopback, 0); return 0; });
        var a = await Udp(dns.Port, Q("www.google.com", 1)); Assert.Equal(2, a[3] & 15); Assert.Equal(0, a[7]);
    }

    /// <summary>הקובץ האמיתי, אם נבנה: אתרים רגילים לא נחסמים בטעות.</summary>
    [Fact] public void RealListsKeepOrdinarySitesOpen()
    {
        var f = Path.Combine(AppContext.BaseDirectory, "../../../../../lists/sites.bin"); if (!File.Exists(f)) return;
        var big = new SiteLists(File.ReadAllBytes(f)); var r = R(P(SiteMode.Filter, Topics.Default)); Assert.True(big.Count > 1_000_000);
        foreach (var s in "google.com google.co.il wikipedia.org he.wikipedia.org youtube.com ynet.co.il gov.il btl.gov.il education.gov.il cms.education.gov.il clalit.co.il maccabi4u.co.il leumi.co.il bankhapoalim.co.il israelpost.co.il rail.co.il egged.co.il walla.co.il mako.co.il nevo.co.il sefaria.org hebrewbooks.org chabad.org.il hidabroot.org yeshiva.org.il openu.ac.il tau.ac.il huji.ac.il technion.ac.il campus.gov.il cet.ac.il lib.cet.ac.il brainpop.co.il matific.com khanacademy.org scratch.mit.edu code.org duolingo.com microsoft.com office.com apple.com amazon.com ebay.com github.com stackoverflow.com wordpress.com blogspot.com tumblr.com reddit.com archive.org zoom.us whatsapp.com spotify.com netflix.com roblox.com minecraft.net canva.com wix.com adobe.com bbc.com nasa.gov gutenberg.org pbs.org archive.org mit.edu drugs.com kids.nationalgeographic.com cloudflare.com amazonaws.com medium.com imdb.com yad2.co.il ksp.co.il".Split(' '))
            Assert.True(r.Block(s, big) is null, s + ": " + r.Block(s, big));
        foreach (var s in "www.pornhub.com xvideos.com 2sex.co.il bet365.com 888casino.com winner.co.il thepiratebay.org tinder.com".Split(' ')) Assert.True(r.Block(s, big) is not null, s);
    }
}
