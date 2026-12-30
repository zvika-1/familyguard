using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
namespace FamilyGuard.Core;

/// <param name="Safety">נושא שגם נטפרי, רימון ודומיהם חוסמים. ברשת מסומנת אין צורך לבדוק אותו שוב.</param>
public record Topic(string Id, string Name, bool Safety, string Sites);

/// <summary>נושאי האתרים. הנושאים הגדולים נשענים גם על sites.bin (ראו lists/build.mjs), והשאר רשומים כאן.</summary>
public static class Topics
{
    public static readonly Topic[] All =
    [
        new("adult", "תוכן למבוגרים", true, "pornhub.com xvideos.com xnxx.com xhamster.com redtube.com youporn.com onlyfans.com chaturbate.com stripchat.com rule34.xxx e-hentai.org nhentai.net"),
        new("gambling", "הימורים", true, "winner.co.il pais.co.il bet365.com 888.com 888casino.com 888poker.com stake.com pokerstars.com betway.com bwin.com partypoker.com 1xbet.com polymarket.com kalshi.com"),
        new("drugs", "סמים ואלכוהול", true, "leafly.com weedmaps.com cannabis.co.il erowid.org"),
        new("dating", "היכרויות", true, "tinder.com bumble.com badoo.com okcupid.com match.com hinge.co grindr.com jdate.com jdate.co.il pof.com happn.com zoosk.com loveme.co.il tagged.com meetme.com atraf.co.il shlish.co.il feeld.co ashleymadison.com"),
        new("piracy", "הורדות פיראטיות", true, "thepiratebay.org 1337x.to rarbg.to yts.mx nyaa.si fitgirl-repacks.site sdarot.tw sdarot.buzz sdarot.tv igg-games.com steamunlocked.net"),
        new("social", "רשתות חברתיות", false, "facebook.com fb.com fbcdn.net facebook.net messenger.com instagram.com cdninstagram.com threads.net threads.com tiktok.com tiktokcdn.com tiktokv.com tiktokcdn-us.com tiktokcdn-eu.com ttwstatic.com musical.ly x.com twitter.com twimg.com t.co snapchat.com sc-cdn.net reddit.com redd.it redditmedia.com redditstatic.com pinterest.com pinimg.com tumblr.com linkedin.com licdn.com bsky.app bsky.social mastodon.social vk.com ok.ru truthsocial.com bereal.com lemon8-app.com 9gag.com 4chan.org quora.com ask.fm"),
        new("video", "וידאו וסרטים", false, "youtube.com youtu.be googlevideo.com ytimg.com youtube-nocookie.com youtubei.googleapis.com youtube.googleapis.com netflix.com nflxvideo.net nflximg.net nflxext.com nflxso.net twitch.tv ttvnw.net jtvnw.net kick.com vimeo.com vimeocdn.com dailymotion.com dmcdn.net disneyplus.com dssott.com primevideo.com hbomax.com max.com hulu.com bilibili.com rumble.com odysee.com crunchyroll.com sting-tv.co.il partnertv.co.il cellcom-tv.co.il plex.tv pluto.tv tubitv.com"),
        new("games", "משחקים", false, "roblox.com rbxcdn.com steampowered.com steamcommunity.com steamstatic.com steamcontent.com epicgames.com epicgames.dev unrealengine.com fortnite.com minecraft.net mojang.com minecraftservices.com ea.com battle.net blizzard.com riotgames.com leagueoflegends.com playvalorant.com ubisoft.com ubi.com playstation.com xbox.com xboxlive.com nintendo.com gog.com itch.io poki.com poki.co.il crazygames.com y8.com friv.com miniclip.com kongregate.com armorgames.com newgrounds.com addictinggames.com coolmathgames.com agame.com silvergames.com now.gg chess.com lichess.org krunker.io agar.io slither.io 1v1.lol shellshock.io brawlstars.com supercell.com clashofclans.com king.com zynga.com gameloft.com nexon.com garena.com curseforge.com ign.com gamespot.com friv.co.il yo-yoo.co.il 4399.com"),
        new("chat", "צ׳אט ושיחות", false, "whatsapp.com whatsapp.net wa.me telegram.org telegram.me t.me web.telegram.org discord.com discord.gg discordapp.com discordapp.net discord.media messenger.com signal.org viber.com skype.com omegle.com ome.tv chatroulette.com monkey.app azar.com chathub.cam emeraldchat.com chatib.us camsurf.com bazoocam.org kik.com wechat.com line.me guilded.gg"),
        new("ai", "בינה מלאכותית", false, "chatgpt.com openai.com oaistatic.com oaiusercontent.com claude.ai gemini.google.com aistudio.google.com copilot.microsoft.com perplexity.ai character.ai poe.com deepseek.com grok.com x.ai meta.ai mistral.ai midjourney.com huggingface.co you.com replika.com janitorai.com crushon.ai candy.ai pi.ai suno.com"),
        new("news", "חדשות", false, "ynet.co.il mako.co.il walla.co.il haaretz.co.il themarker.com israelhayom.co.il maariv.co.il n12.co.il 13tv.co.il kan.org.il now14.co.il c14.co.il globes.co.il calcalist.co.il rotter.net inn.co.il srugim.co.il kikar.co.il bhol.co.il jdn.co.il kolhazman.co.il news1.co.il zman.co.il timesofisrael.com jpost.com cnn.com bbc.com bbc.co.uk foxnews.com nytimes.com theguardian.com reuters.com dailymail.co.uk"),
        new("shopping", "קניות", false, "aliexpress.com aliexpress.us alicdn.com alibaba.com temu.com shein.com amazon.com amazon.co.uk amazon.de ebay.com etsy.com asos.com next.co.il zap.co.il ksp.co.il ivory.co.il yad2.co.il terminalx.com zara.com hm.com walmart.com wish.com iherb.com wolt.com 10bis.co.il lastprice.co.il bug.co.il fox.co.il castro.com renuar.co.il adika.com")
    ];
    public static string Name(string id) => All.FirstOrDefault(t => t.Id == id)?.Name ?? id;
    public static readonly string[] Default = ["adult", "gambling", "drugs", "dating", "piracy"];

    static HashSet<string> Set(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    static readonly Dictionary<string, HashSet<string>> ByTopic = All.ToDictionary(t => t.Id, t => Set(t.Sites));

    /// <summary>כלים שמסתירים מהסינון לאן גולשים. נחסמים תמיד כשהסינון פועל.</summary>
    public static readonly HashSet<string> Bypass = Set("""
        dns.google dns64.dns.google cloudflare-dns.com one.one.one.one 1dot1dot1dot1.cloudflare-dns.com quad9.net opendns.com adguard-dns.com adguard-dns.io nextdns.io cleanbrowsing.org controld.com doh.li dns.sb mullvad.net
        use-application-dns.net mask.icloud.com mask-h2.icloud.com mask-api.icloud.com translate.goog
        nordvpn.com expressvpn.com surfshark.com protonvpn.com hola.org tunnelbear.com windscribe.com cyberghostvpn.com privateinternetaccess.com hotspotshield.com urban-vpn.com urbanvpn.com hide.me vpngate.net betternet.co zenmate.com touchvpn.net veepn.com browsec.com ipvanish.com vyprvpn.com purevpn.com atlasvpn.com planetvpn.com freevpnplanet.com setupvpn.com itopvpn.com
        torproject.org psiphon.ca psiphon3.com ultrasurf.us getlantern.org lantern.io hidemyass.com hidester.com kproxy.com croxyproxy.com croxyproxy.net croxy.org proxysite.com proxyium.com blockaway.net 4everproxy.com whoer.net filterbypass.me genmirror.com ultraviolet.site holyubofficial.net
        """);
    /// <summary>מנועי חיפוש שאי אפשר לכפות עליהם חיפוש בטוח.</summary>
    public static readonly HashSet<string> OtherSearch = Set("yandex.com yandex.ru ya.ru search.yahoo.com startpage.com qwant.com ecosia.org search.brave.com swisscows.com baidu.com mojeek.com searx.be searx.space metager.org dogpile.com gibiru.com ask.com search.aol.com lycos.com you.com kagi.com presearch.com");
    /// <summary>מה ש-Windows, האישורים הדיגיטליים, שירותי הסינון ו-Family Guard צריכים כדי לעבוד. לא נחסם ולא נרשם.</summary>
    static readonly HashSet<string> System = Set("""
        microsoft.com windows.com windowsupdate.com windows.net msftconnecttest.com msftncsi.com microsoftonline.com msauth.net msftauth.net live.com office.net office.com s-microsoft.com msedge.net aka.ms trafficmanager.net
        digicert.com verisign.com globalsign.com letsencrypt.org lencr.org pki.goog sectigo.com usertrust.com comodoca.com entrust.net amazontrust.com identrust.com godaddy.com
        gstatic.com googleapis.com gvt1.com gvt2.com firebasedatabase.app zvika-1.github.io github.com release-assets.githubusercontent.com
        netfree.link netsparkmobile.com netspark.com netm.co.il rimon.net.il neto.net.il etrog.net.il
        """);
    /// <summary>שרתים שאתרים אחרים נשענים עליהם. ברשימה לבנה הם פתוחים, אחרת כמעט שום אתר לא היה נראה תקין.</summary>
    static readonly HashSet<string> Shared = Set("""
        cloudfront.net akamai.net akamaized.net akamaihd.net akamaiedge.net edgekey.net edgesuite.net fastly.net fastlylb.net azureedge.net azurefd.net jsdelivr.net unpkg.com cdnjs.cloudflare.com bootstrapcdn.com jquery.com typekit.net fontawesome.com hcaptcha.com recaptcha.net challenges.cloudflare.com wixstatic.com parastorage.com wp.com gravatar.com googleusercontent.com
        """);
    /// <summary>פרסום ומדידה: נטענים בתוך אתרים אחרים, ולכן לא מופיעים בדוח.</summary>
    static readonly HashSet<string> Noise = Set("""
        doubleclick.net google-analytics.com googletagmanager.com googlesyndication.com googleadservices.com googletagservices.com adservice.google.com taboola.com outbrain.com criteo.com adnxs.com scorecardresearch.com hotjar.com clarity.ms bing.net msn.com connect.facebook.net facebook.net platform.twitter.com t.co amazon-adsystem.com rubiconproject.com pubmatic.com casalemedia.com openx.net adsrvr.org demdex.net omtrdc.net newrelic.com nr-data.net sentry.io segment.io mixpanel.com cookielaw.org onetrust.com quantserve.com moatads.com adform.net smartadserver.com teads.tv yimg.com mozilla.org mozilla.net mozilla.com firefox.com brave.com opera.com clients.google.com accounts.google.com ocsp.org app-measurement.com branch.io appsflyer.com nvidia.com adobe.com dropbox.com
        """);

    /// <summary>שרתים נוספים שאתר מוכר צריך. כשההורים מאשרים את האתר, גם אלה נפתחים.</summary>
    static readonly Dictionary<string, HashSet<string>> Parts = new()
    {
        ["youtube.com"] = Set("youtu.be googlevideo.com ytimg.com ggpht.com youtube-nocookie.com youtubei.googleapis.com youtube.googleapis.com accounts.google.com"),
        ["wikipedia.org"] = Set("wikimedia.org wikidata.org mediawiki.org"), ["google.com"] = Set("google.co.il googleusercontent.com ggpht.com"), ["google.co.il"] = Set("google.com googleusercontent.com ggpht.com"),
        ["facebook.com"] = Set("fbcdn.net facebook.net fbsbx.com fb.com messenger.com"), ["instagram.com"] = Set("cdninstagram.com fbcdn.net facebook.com"), ["whatsapp.com"] = Set("whatsapp.net wa.me fbcdn.net"),
        ["tiktok.com"] = Set("tiktokcdn.com tiktokv.com tiktokcdn-us.com tiktokcdn-eu.com ttwstatic.com byteoversea.com ibyteimg.com"), ["x.com"] = Set("twitter.com twimg.com t.co"), ["twitter.com"] = Set("x.com twimg.com t.co"),
        ["discord.com"] = Set("discord.gg discordapp.com discordapp.net discord.media"), ["telegram.org"] = Set("telegram.me t.me"), ["reddit.com"] = Set("redd.it redditmedia.com redditstatic.com"), ["pinterest.com"] = Set("pinimg.com"), ["linkedin.com"] = Set("licdn.com"),
        ["netflix.com"] = Set("nflxvideo.net nflximg.net nflxext.com nflxso.net"), ["twitch.tv"] = Set("ttvnw.net jtvnw.net"), ["vimeo.com"] = Set("vimeocdn.com"), ["spotify.com"] = Set("scdn.co spotifycdn.com"),
        ["roblox.com"] = Set("rbxcdn.com"), ["minecraft.net"] = Set("mojang.com minecraftservices.com xboxlive.com xbox.com"), ["steampowered.com"] = Set("steamcommunity.com steamstatic.com steamcontent.com"), ["epicgames.com"] = Set("epicgames.dev unrealengine.com fortnite.com"),
        ["khanacademy.org"] = Set("kastatic.org kasandbox.org"), ["chatgpt.com"] = Set("openai.com oaistatic.com oaiusercontent.com"), ["github.com"] = Set("githubusercontent.com githubassets.com"), ["scratch.mit.edu"] = Set("scratch.org"),
        ["ynet.co.il"] = Set("yit.co.il ynet-pic1.yit.co.il"), ["mako.co.il"] = Set("n12.co.il"), ["aliexpress.com"] = Set("alicdn.com aliexpress-media.com"), ["amazon.com"] = Set("ssl-images-amazon.com media-amazon.com"), ["zoom.us"] = Set("zoom.com zoomgov.com")
    };
    public static IEnumerable<string> WithParts(IEnumerable<string> sites) => sites.SelectMany(s => Parts.TryGetValue(s, out var p) ? p.Append(s) : [s]);

    // ---------- בדיקות על שם אתר ----------

    /// <summary>השם עצמו, ואז כל מה שמעליו: a.b.co.il, b.co.il, co.il.</summary>
    public static IEnumerable<string> Up(string host)
    {
        while (host.Contains('.')) { yield return host; host = host[(host.IndexOf('.') + 1)..]; }
    }
    static bool In(HashSet<string> set, string host) => Up(host).Any(set.Contains);
    public static bool IsSystem(string host) => In(System, host);
    public static bool IsShared(string host) => In(Shared, host);
    public static bool IsBypass(string host) => In(Bypass, host);
    public static bool IsOtherSearch(string host) => In(OtherSearch, host);

    public static string? Find(string host, IEnumerable<string> topics, SiteLists? big) =>
        topics.FirstOrDefault(t => (ByTopic.TryGetValue(t, out var s) && In(s, host)) || big?.Has(t, host) == true);

    static readonly HashSet<string> Second = ["co", "org", "gov", "ac", "net", "com", "muni", "k12", "idf", "edu"];
    /// <summary>האתר בלי תתי-אתרים: he.wikipedia.org ← wikipedia.org, www.x.co.il ← x.co.il.</summary>
    public static string Site(string host)
    {
        var p = host.Split('.');
        int n = p.Length > 2 && p[^1].Length == 2 && Second.Contains(p[^2]) ? 3 : 2;
        return p.Length <= n ? host : string.Join('.', p[^n..]);
    }

    static readonly HashSet<string> Front = ["www", "m", "he", "en", "web", "mobile", "app", "play", "mail", "docs", "drive", "classroom", "meet", "maps", "translate", "news", "sites", "photos", "calendar", "shop", "store", "blog", "home", "edu", "lms", "moodle", "images"];
    /// <summary>שם להצגה בדוח, או null אם זה כנראה לא אתר שמישהו פתח אלא שרת שנטען בתוך אתר אחר.</summary>
    public static string? Visited(string host)
    {
        if (IsSystem(host) || IsShared(host) || In(Noise, host) || !host.Contains('.')) return null;
        var site = Site(host);
        if (host == site || host == "www." + site) return site;
        var sub = host[..^(site.Length + 1)];
        return !Front.Contains(sub) ? null : site is "google.com" or "microsoft.com" ? host : site;
    }

    /// <summary>מה שהוקלד או הודבק ← שם אתר נקי. null = לא אתר.</summary>
    public static string? Clean(string? text)
    {
        var s = (text ?? "").Trim().ToLowerInvariant();
        int i = s.IndexOf("://", StringComparison.Ordinal); if (i >= 0) s = s[(i + 3)..];
        s = s.Split('/', '?', '#')[0]; s = s[(s.LastIndexOf('@') + 1)..].Split(':')[0].Trim('.', '*', ' ');
        if (s.StartsWith("www.") && s.Count(c => c == '.') > 1) s = s[4..];
        try { s = new global::System.Globalization.IdnMapping().GetAscii(s); } catch (ArgumentException) { return null; }
        return s.Length <= 253 && global::System.Text.RegularExpressions.Regex.IsMatch(s, @"^([a-z0-9_]([a-z0-9_-]*[a-z0-9_])?\.)+[a-z][a-z0-9-]*[a-z0-9]$") ? s : null;
    }
}

/// <summary>הרשימות הגדולות מתוך sites.bin: גיבוב של 5 בתים לכל אתר, ממוין.</summary>
public class SiteLists
{
    readonly Dictionary<string, byte[]> _t = new();
    public int Count => _t.Values.Sum(b => b.Length / 5);

    public SiteLists(byte[] file)
    {
        if (file.Length < 4 || !file.AsSpan(0, 4).SequenceEqual("FGL1"u8)) throw new InvalidDataException("sites.bin לא תקין");
        for (int i = 4; i < file.Length;)
        {
            int len = file[i++]; var name = Encoding.ASCII.GetString(file, i, len); i += len;
            int n = checked((int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(i)) * 5); i += 4;
            _t[name] = file.AsSpan(i, n).ToArray(); i += n;
        }
    }

    public bool Has(string topic, string host)
    {
        if (!_t.TryGetValue(topic, out var b)) return false;
        Span<byte> h = stackalloc byte[32];
        foreach (var s in Topics.Up(host))
        {
            SHA256.HashData(Encoding.ASCII.GetBytes(s), h);
            int lo = 0, hi = b.Length / 5 - 1;
            while (lo <= hi)
            {
                int m = (lo + hi) / 2, c = h[..5].SequenceCompareTo(b.AsSpan(m * 5, 5));
                if (c == 0) return true;
                if (c < 0) hi = m - 1; else lo = m + 1;
            }
        }
        return false;
    }
}
