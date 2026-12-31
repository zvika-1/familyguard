using System.Text.Json;
namespace FamilyGuard.Core;

/// <summary>מה שמשותף לכל המחשבים והטלפונים, כרשימה שטוחה של נתיב ← JSON. סיסמת ההורים נשארת מקומית בכל מחשב.</summary>
public static class SyncMap
{
    public class UserNode { public UserPolicy Policy { get; set; } = new(); public string? Hash { get; set; } }
    public class SettingsNode { public List<int> WarnMinutes { get; set; } = new(); public bool SignOutOnAway { get; set; } = true; public string City { get; set; } = Shabbat.DefaultCity; public List<NetworkMark>? Networks { get; set; } = new(); }

    public static Dictionary<string, string> Export(Family f)
    {
        var d = new Dictionary<string, string>();
        foreach (var u in f.Config.Users) d["users/" + u.Id] = Json.To(new UserNode { Policy = u, Hash = f.Config.UserHashes.GetValueOrDefault(u.Id) });
        d["settings"] = Json.To(new SettingsNode { WarnMinutes = f.Config.WarnMinutes, SignOutOnAway = f.Config.SignOutOnAway, City = f.Config.City, Networks = f.Config.Networks });
        foreach (var g in f.State.Grants) d["grants/" + g.Id] = Json.To(g);
        foreach (var r in f.State.Requests) d["requests/" + r.Id] = Json.To(r);
        foreach (var r in f.State.Rewards) d["rewards/" + r.Id] = Json.To(r);
        foreach (var (k, list) in Lists(f)) foreach (var o in list) d[$"overrides/{k}/{o.UserId}"] = Json.To(o);
        return d;
    }

    static IEnumerable<(string, List<Override>)> Lists(Family f) => [("pause", f.State.Pauses), ("lock", f.State.Locks), ("nonet", f.State.NoInternet)];

    /// <summary>אותו תוכן בסדר שדות קבוע, כדי שהשוואה לא תיכשל בגלל מי שכתב. null = לא תקין.</summary>
    public static string? Normalize(string path, string json)
    {
        try
        {
            return path.Split('/')[0] switch
            {
                "users" => Json.From<UserNode>(json) is { Policy: { } p } n && p.Id == path[6..] && Valid(p) ? Json.To(n) : null,
                "settings" => Json.To(Json.From<SettingsNode>(json)),
                "grants" => Json.From<Grant>(json) is var g && g.Id == path[7..] ? Json.To(g) : null,
                "requests" => Json.From<TimeRequest>(json) is var r && r.Id == path[9..] ? Json.To(r) : null,
                "rewards" => Json.From<Reward>(json) is var w && w.Id == path[8..] && w.Minutes is > 0 and <= 1440 && w.UsedDay is not null && w.Day is not null ? Json.To(w) : null,
                "overrides" => Json.From<Override>(json) is var o && path.EndsWith("/" + o.UserId) ? Json.To(o) : null,
                _ => null
            };
        }
        catch (JsonException) { return null; }
    }

    static bool Valid(UserPolicy p) =>
        !string.IsNullOrWhiteSpace(p.DisplayName) && p.TimeUpList is not null && p.Tasks is not null && p.Apps is not null && p.HomeworkApps is not null && p.BlockedTopics is not null && p.BlockedSites is not null && p.AllowedSites is not null && p.ShabbatBefore is null or (>= 0 and <= 1440) && p.ShabbatAfter is null or (>= 0 and <= 1440) && p.Hours.All(h => h.Key is >= 0 and < 7 && h.Value.All(r => r.Start >= 0 && r.End <= 1440 && r.Start < r.End));

    public static void Import(Family f, string path, string? json)
    {
        var id = path[(path.LastIndexOf('/') + 1)..];
        switch (path.Split('/')[0])
        {
            case "users":
                int i = f.Config.Users.FindIndex(u => u.Id == id);
                if (json is null) { if (i >= 0) f.Forget(f.Config.Users[i]); break; }
                var n = Json.From<UserNode>(json);
                if (i >= 0) f.Config.Users[i] = n.Policy; else f.Config.Users.Add(n.Policy);
                if (n.Hash is null) f.Config.UserHashes.Remove(id); else f.Config.UserHashes[id] = n.Hash;
                break;
            case "settings":
                if (json is null) break;
                var s = Json.From<SettingsNode>(json);
                (f.Config.WarnMinutes, f.Config.SignOutOnAway, f.Config.City, f.Config.Networks) = (s.WarnMinutes, s.SignOutOnAway, Shabbat.Find(s.City).Name, s.Networks ?? new());
                break;
            case "grants": Put(f.State.Grants, g => g.Id == id, json); break;
            case "requests": Put(f.State.Requests, r => r.Id == id, json); break;
            case "rewards": Put(f.State.Rewards, r => r.Id == id, json); break;
            case "overrides":
                var kind = path.Split('/')[1];
                foreach (var (k, list) in Lists(f)) if (k == kind) Put(list, o => o.UserId == id, json);
                break;
        }
    }

    static void Put<T>(List<T> list, Predicate<T> same, string? json) { list.RemoveAll(same); if (json is not null) list.Add(Json.From<T>(json)); }
}

public class CloudConfig
{
    public string ApiKey { get; set; } = "";
    public string DatabaseURL { get; set; } = "";
    /// <summary>רק לבדיקות מול סביבת הדמה, למשל http://127.0.0.1:9099</summary>
    public string? AuthEmulator { get; set; }
    public string? Namespace { get; set; }
    public bool Ready => ApiKey != "" && DatabaseURL != "";

    public static CloudConfig Load(string file)
    {
        try { return JsonSerializer.Deserialize<CloudConfig>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }
}

/// <summary>הקישור של המחשב הזה למשפחה. נשמר בתיקייה שסגורה לילדים.</summary>
public class CloudLink
{
    public string? FamilyId { get; set; }
    public string Uid { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public string ComputerName { get; set; } = "";
    /// <summary>המצב האחרון ששני הצדדים הסכימו עליו. לפיו יודעים מי שינה מה.</summary>
    public Dictionary<string, string> Base { get; set; } = new();
    public DateTimeOffset AuditSent { get; set; }
}
