namespace FamilyGuard.Core;

/// <summary>איך מסננים אתרים: לא נוגעים, לפי נושאים ורשימות, או רק אתרים שברשימה.</summary>
public enum SiteMode { Off, Filter, Only }

/// <param name="Reason">null = האתר נפתח. אחרת, למה הוא נחסם.</param>
public record SiteHit(string UserId, string Site, string? Reason);

/// <summary>רשת שההורים סימנו: מי מסנן בה. Id נגזר מהנתב, ולכן זהה בכל המחשבים שבבית.</summary>
public class NetworkMark
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>"" = אין סינון ברשת הזאת, גם אם זוהה משהו.</summary>
    public string Provider { get; set; } = "";
    /// <summary>לבדוק את כל הנושאים גם כאן, בנוסף לספק.</summary>
    public bool FilterToo { get; set; }
}

/// <param name="Detected">שירות סינון שזוהה ברשת. "" = לא זוהה.</param>
public record NetworkInfo(string Id, string Name, string Detected);

public static class Providers
{
    public static readonly (string Id, string Name)[] All = [("netfree", "נטפרי"), ("rimon", "רימון / נטספארק"), ("etrog", "אתרוג"), ("other", "סינון אחר")];
    public static string Name(string id) => All.FirstOrDefault(p => p.Id == id).Name ?? id;
    /// <summary>שירותי הסינון חותמים מחדש על האתרים. השם שבחתימה מגלה מי הם.</summary>
    public static string FromCertificate(string names) =>
        names.Contains("netfree", StringComparison.OrdinalIgnoreCase) ? "netfree"
        : names.Contains("rimon", StringComparison.OrdinalIgnoreCase) || names.Contains("netspark", StringComparison.OrdinalIgnoreCase) ? "rimon"
        : names.Contains("etrog", StringComparison.OrdinalIgnoreCase) ? "etrog" : "";
}

/// <summary>הכללים שחלים עכשיו על מי שמחובר. לא משתנה אחרי שנוצר, ולכן בטוח לשימוש מכמה כיוונים יחד.</summary>
public class SiteRules
{
    public required string UserId { get; init; }
    /// <summary>מזהה את התוכן: שונה = צריך להחליף כללים.</summary>
    public required string Key { get; init; }
    public bool Open { get; init; }                     // השהיה: רק רושמים
    public bool Only { get; init; }
    public bool SafeSearch { get; init; }
    public bool SafeYoutube { get; init; }
    string[] _topics = []; HashSet<string> _allowed = [], _blocked = [], _granted = [];

    /// <summary>null = אין מה לסנן.</summary>
    public static SiteRules? For(UserPolicy p, Decision d, IEnumerable<string> granted, bool filteredNetwork)
    {
        if (!p.Enabled || (!d.Internet && !d.SitesOnly) || (p.Sites == SiteMode.Off && !d.SitesOnly)) return null;
        var g = granted.Order(StringComparer.Ordinal).ToArray();
        var topics = p.BlockedTopics.Where(t => !filteredNetwork || Topics.All.FirstOrDefault(x => x.Id == t) is not { Safety: true }).ToArray();
        bool filter = p.Sites != SiteMode.Off, search = filter && p.SafeSearch && !filteredNetwork, tube = filter && p.SafeYoutube && !filteredNetwork;
        return new()
        {
            UserId = p.Id, Open = d.Paused && !d.SitesOnly, Only = d.SitesOnly || p.Sites == SiteMode.Only, SafeSearch = search, SafeYoutube = tube, _topics = topics,
            // כשהאינטרנט חסום, רק מה שאושר עכשיו נפתח ולא כל הרשימה הקבועה
            _allowed = d.SitesOnly ? [] : Topics.WithParts(p.AllowedSites).ToHashSet(), _blocked = filter ? p.BlockedSites.ToHashSet() : [], _granted = Topics.WithParts(g).ToHashSet(),
            Key = Json.To(new { p.Id, d.Paused, d.SitesOnly, p.Sites, topics, p.BlockedSites, p.AllowedSites, search, tube, g })
        };
    }

    /// <summary>למה האתר חסום. null = מותר.</summary>
    public string? Block(string host, SiteLists? big)
    {
        if (Open) return null;
        foreach (var s in Topics.Up(host))              // הכלל המדויק יותר קובע, ואישור גובר על חסימה
        {
            if (_granted.Contains(s) || _allowed.Contains(s)) return null;
            if (_blocked.Contains(s)) return "ההורים חסמו את האתר";
        }
        if (Topics.IsBypass(host)) return "כלי שעוקף את הסינון";
        if (_topics.Length > 0 && Topics.Find(host, _topics, null) is { } own) return Topics.Name(own);     // לפני "מערכת": למשל Copilot
        if (Topics.IsSystem(host)) return null;
        if (Only) return Topics.IsShared(host) ? null : "לא ברשימת האתרים המותרים";
        if (SafeSearch && Topics.IsOtherSearch(host)) return "מנוע חיפוש בלי חיפוש בטוח";
        return Topics.Find(host, _topics, big) is { } t ? Topics.Name(t) : null;
    }

    /// <summary>לאיזה שרת להפנות, כדי שהחיפוש יהיה בטוח. null = בלי שינוי.</summary>
    public string? Redirect(string host)
    {
        if (Open) return null;
        if (SafeSearch)
        {
            if (host is "duckduckgo.com" or "www.duckduckgo.com") return "safe.duckduckgo.com";
            if (host is "bing.com" or "www.bing.com") return "strict.bing.com";
            var g = host.StartsWith("www.") ? host[4..] : host;
            if (System.Text.RegularExpressions.Regex.IsMatch(g, @"^google\.(com|co\.[a-z]{2}|com\.[a-z]{2}|[a-z]{2})$")) return "forcesafesearch.google.com";
        }
        return SafeYoutube && host is ("youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtubei.googleapis.com" or "youtube.googleapis.com" or "www.youtube-nocookie.com") ? "restrict.youtube.com" : null;
    }
}
