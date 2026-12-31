namespace FamilyGuard.Core;

/// <summary>מצב המשפחה במחשב הזה וכל הפעולות עליו. הקורא אחראי לנעילה (lock) ולשמירה.</summary>
public class Family(FamilyConfig config, FamilyState state)
{
    public FamilyConfig Config { get; } = config;
    public FamilyState State { get; } = state;
    public readonly Throttle Throttle = new();

    public bool IsSetUp => Config.ParentHash is not null;

    /// <summary>אזור הזמן נקבע בהגדרה הראשונה: משתמש רגיל יכול לשנות אותו ב-Windows וכך "להרוויח" שעות.</summary>
    public TimeZoneInfo Zone =>
        TimeZoneInfo.TryFindSystemTimeZoneById(Config.TimeZoneId, out var tz) ? tz : TimeZoneInfo.Local;

    public UserPolicy ById(string? id) =>
        Config.Users.FirstOrDefault(u => u.Id == id) ?? throw new UserError("המשתמש לא נמצא");

    public string SetUp(string password, DateTimeOffset now)
    {
        if (IsSetUp) throw new UserError("התוכנה כבר הוגדרה");
        SetPassword(password);
        var code = Passwords.NewRecoveryCode();
        Config.RecoveryHash = Passwords.Hash(Passwords.NormalizeRecovery(code));
        Config.TimeZoneId = TimeZoneInfo.Local.Id;
        Audit("הורה", "ההגדרה הראשונה הושלמה", now);
        return code;
    }

    public void SetPassword(string password)
    {
        if (password.Length < 6) throw new UserError("סיסמת ההורים צריכה לפחות 6 תווים");
        Config.ParentHash = Passwords.Hash(password);
    }

    /// <summary>בודק סיסמת הורה, כולל האטה אחרי ניסיונות כושלים.</summary>
    public void RequireParent(string? password, string who, DateTimeOffset now) =>
        Check(password ?? "", Config.ParentHash, WrongParent, who, now);
    const string WrongParent = "סיסמת ההורים שגויה";

    /// <summary>שחזור: קוד השחזור מתחלף בכל שימוש.</summary>
    public string Recover(string? code, string newPassword, string who, DateTimeOffset now)
    {
        Check(Passwords.NormalizeRecovery(code ?? ""), Config.RecoveryHash, "קוד השחזור שגוי", who, now);
        SetPassword(newPassword);
        var next = Passwords.NewRecoveryCode();
        Config.RecoveryHash = Passwords.Hash(Passwords.NormalizeRecovery(next));
        Alert(who, "סיסמת ההורים אופסה בעזרת קוד שחזור", now);
        return next;
    }

    void Check(string secret, string? hash, string error, string who, DateTimeOffset now, string? key = null)
    {
        key ??= who;
        var wait = Throttle.Wait(key, now);
        if (wait > TimeSpan.Zero) throw new UserError($"יותר מדי ניסיונות. נסו שוב בעוד {Math.Ceiling(wait.TotalSeconds)} שניות");
        if (!Passwords.Verify(secret, hash))
        {
            Throttle.Fail(key, now);
            Audit(who, error, now);
            if (error == WrongParent && State.Audit.Count(a => a.Text == error && now - a.At < TimeSpan.FromMinutes(30)) >= 3)
                Alert(who, "כמה ניסיונות עם סיסמת הורים שגויה", now);
            throw new UserError(error);
        }
        Throttle.Reset(key);
    }

    public Decision Evaluate(UserPolicy u, DateTimeOffset now) => PolicyEngine.Evaluate(u, State, now, Zone, Shabbat.Find(Config.City));
    public string? AppBlockReason(UserPolicy u, string exe, DateTimeOffset now) =>
        PolicyEngine.AppBlockReason(u, State, exe, now, Zone, Shabbat.Find(Config.City));
    public string AppName(string exe) => AppNames.Of(State, exe);

    public string DayOf(DateTimeOffset t) => PolicyEngine.DayKey(TimeZoneInfo.ConvertTime(t, Zone).DateTime);

    DayUsage Today(UserPolicy u, DateTimeOffset now)
    {
        if (!State.Usage.TryGetValue(u.Id, out var days)) State.Usage[u.Id] = days = new();
        var key = PolicyEngine.DayKey(TimeZoneInfo.ConvertTime(now, Zone).DateTime);
        if (!days.TryGetValue(key, out var d)) days[key] = d = new();
        return d;
    }

    public double UsedToday(UserPolicy u, DateTimeOffset now) => PolicyEngine.Usage(State, u.Id, DayOf(now)).Minutes;

    /// <summary>זמן בהשהיה, או אחרי שנגמר הזמן, לא נספר במכסה, אבל שימוש בתוכנות כן נרשם בדוח.</summary>
    public void AddUsage(UserPolicy u, double minutes, IEnumerable<string> apps, DateTimeOffset now)
    {
        var d = Today(u, now);
        if (Evaluate(u, now) is { Paused: false, Limited: false }) { if (u.FreeHomework) d.Homework += minutes; else d.Minutes += minutes; }
        foreach (var a in apps.Select(PolicyEngine.NormalizeExe).Distinct())
            d.Apps[a] = d.Apps.GetValueOrDefault(a) + minutes;
    }

    public void Grant(string userId, GrantKind kind, string value, int minutes, DateTimeOffset now)
    {
        var u = ById(userId);
        CheckMinutes(minutes);
        if (kind == GrantKind.App && string.IsNullOrWhiteSpace(value)) throw new UserError("חסר שם תוכנה");
        if (kind == GrantKind.Site) value = CheckSite(value);
        State.Grants.Add(new() { UserId = u.Id, Kind = kind, Value = value, Until = now.AddMinutes(minutes) });
        State.Requests.RemoveAll(r => r.UserId == u.Id && r.Task == "" && r.Kind == kind && (kind is not (GrantKind.App or GrantKind.Site) || r.Value == value));
        Audit(u.DisplayName, $"אושר: {KindName(kind)} {(kind == GrantKind.App ? AppName(value) : value)} ל-{minutes} דקות", now);
    }

    /// <summary>הקישור המלא, רק אם הוא באמת קישור לדף.</summary>
    static string LinkOf(string value) =>
        value.Contains('/') && Uri.TryCreate(value.Contains("://") ? value : "https://" + value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.PathAndQuery.Length > 1 ? Cut(uri.AbsoluteUri, 500) : "";

    public void AddRequest(UserPolicy u, GrantKind kind, string value, string reason, DateTimeOffset now, int minutes = 0)
    {
        var link = "";
        if (kind == GrantKind.Site)
        {
            link = LinkOf(value);
            value = CheckSite(value);
        }
        else if (kind == GrantKind.Images) (link, value) = (LinkOf(value), "");
        State.Requests.RemoveAll(r => r.UserId == u.Id && r.Task == "" && r.Kind == kind);   // בקשה אחת פתוחה מכל סוג
        State.Requests.Add(new()
        {
            Link = link,
            UserId = u.Id, UserName = u.DisplayName, Kind = kind, At = now, Minutes = minutes is > 0 and <= 1440 ? minutes : 0,
            Value = Cut(value, 100), Reason = Cut(reason, 300)
        });
    }

    // ---------- משימות ופרסים ----------

    public string TaskState(UserPolicy u, Chore t, DateTimeOffset now) =>
        State.Requests.Any(r => r.UserId == u.Id && r.Task == t.Id) ? "pending" : State.Rewards.Any(r => r.UserId == u.Id && r.TaskId == t.Id && r.Day == DayOf(now)) ? "done" : "";
    public List<Reward> Unused(UserPolicy u) => State.Rewards.Where(r => r.UserId == u.Id && r.UsedDay == "").OrderBy(r => r.Day).ToList();

    public void TaskDone(UserPolicy u, string? id, DateTimeOffset now)
    {
        var t = u.Tasks.FirstOrDefault(t => t.Id == id) ?? throw new UserError("המשימה כבר לא קיימת");
        if (TaskState(u, t, now) is { Length: > 0 } s) throw new UserError(s == "pending" ? "המשימה כבר ממתינה לאישור ההורים" : "המשימה כבר אושרה היום");
        State.Requests.Add(new() { UserId = u.Id, UserName = u.DisplayName, Kind = GrantKind.Time, Task = t.Id, Reason = t.Name, Minutes = t.Minutes, At = now });
        Audit(u.DisplayName, $"דיווח על משימה: {t.Name}", now);
    }

    /// <summary>הורה מאשר שהמשימה נעשתה.</summary>
    public Reward GiveReward(string? requestId, DateTimeOffset now)
    {
        var q = State.Requests.FirstOrDefault(r => r.Id == requestId && r.Task != "") ?? throw new UserError("הבקשה כבר טופלה");
        var u = ById(q.UserId);
        var r = new Reward { UserId = u.Id, TaskId = q.Task, Text = q.Reason, Minutes = Math.Clamp(q.Minutes, 1, 1440), Day = DayOf(q.At) };
        State.Rewards.Add(r); State.Requests.Remove(q); u.Tasks.RemoveAll(t => t.Once && t.Id == q.Task);
        Audit(u.DisplayName, $"פרס על {r.Text}: {r.Minutes} דקות", now);
        return r;
    }

    public void DropReward(string? id, DateTimeOffset now)
    {
        if (State.Rewards.FirstOrDefault(r => r.Id == id) is not { } r) return;
        State.Rewards.Remove(r); Audit(ById(r.UserId).DisplayName, $"פרס בוטל: {r.Text}", now);
    }

    /// <summary>הפרס מגדיל את המכסה של היום. לא פותח שעות סגורות, שבת או נעילה, ואז הוא נשאר לפעם אחרת.</summary>
    public void UseReward(UserPolicy u, string? id, DateTimeOffset now)
    {
        var r = Unused(u).FirstOrDefault(r => r.Id == id) ?? throw new UserError("כבר השתמשת בפרס הזה");
        var local = TimeZoneInfo.ConvertTime(now, Zone).DateTime;
        if (!u.Enabled || u.WeeklyMinutes is null && !u.DailyMinutes.ContainsKey(HebrewDays.Index(u, local))) throw new UserError("היום אין לך הגבלת זמן, ולכן כדאי לשמור את הפרס");
        r.UsedDay = DayOf(now);
        if (Evaluate(u, now) is { Allowed: false } or { Limited: true }) { var why = Evaluate(u, now).Reason; r.UsedDay = ""; throw new UserError($"הפרס לא יעזור עכשיו: {why}. הוא נשמר לפעם אחרת"); }
        Audit(u.DisplayName, $"שימוש בפרס: {r.Minutes} דקות", now);
    }

    static List<Chore> CheckTasks(List<Chore>? l)
    {
        l = (l ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Name)).Take(20).ToList();
        foreach (var t in l) { t.Name = Cut(t.Name.Trim(), 60); if (t.Minutes is < 1 or > 600) throw new UserError($"המשימה \"{t.Name}\": צריך מספר דקות בין 1 ל-600"); }
        return l;
    }

    public void SetOverride(List<Override> list, string userId, int minutes, string what, DateTimeOffset now)
    {
        var name = userId == "*" ? "כולם" : ById(userId).DisplayName;
        list.RemoveAll(o => o.UserId == userId);
        if (minutes > 0)
        {
            CheckMinutes(minutes);
            list.Add(new() { UserId = userId, Until = now.AddMinutes(minutes) });
        }
        Audit(name, minutes > 0 ? $"{what} ל-{minutes} דקות" : $"{what}: בוטל", now);
    }

    static string CheckSite(string s) => Topics.Clean(s) ?? throw new UserError($"\"{Cut(s, 60)}\" לא נראה כמו כתובת של אתר. דוגמה: example.com");
    static List<string> CheckSites(List<string> l) => l.Where(s => !string.IsNullOrWhiteSpace(s)).Select(CheckSite).Distinct().Take(500).ToList();

    /// <summary>לתמיד: האתר נכנס לרשימת המותרים או החסומים של הילד.</summary>
    public void KeepSite(string userId, string site, bool allow, DateTimeOffset now)
    {
        var u = ById(userId); site = CheckSite(site);
        var (to, from) = allow ? (u.AllowedSites, u.BlockedSites) : (u.BlockedSites, u.AllowedSites);
        from.Remove(site); if (!to.Contains(site)) to.Add(site);
        if (u.Sites == SiteMode.Off) u.Sites = SiteMode.Filter;
        State.Requests.RemoveAll(r => r.UserId == u.Id && r.Kind == GrantKind.Site && r.Value == site);
        Audit(u.DisplayName, $"אתר {(allow ? "אושר" : "נחסם")} לתמיד: {site}", now);
    }

    public void MarkNetwork(string? id, string? name, string? provider, bool filterToo, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new UserError("המחשב לא מחובר עכשיו לרשת");
        Config.Networks.RemoveAll(n => n.Id == id);
        if (provider is null) return;                   // חזרה לזיהוי אוטומטי
        if (provider != "" && Providers.All.All(p => p.Id != provider)) throw new UserError("סוג סינון לא מוכר");
        Config.Networks.Add(new() { Id = id, Name = Cut(name ?? "", 60), Provider = provider, FilterToo = filterToo });
        Audit("הורים", $"הרשת {name} סומנה: {(provider == "" ? "בלי סינון" : Providers.Name(provider))}", now);
    }

    /// <summary>הרשת כבר מסוננת, ולכן לא בודקים שוב את מה שהספק חוסם ממילא.</summary>
    public bool Filtered(NetworkInfo? n) => n is not null && (Config.Networks.FirstOrDefault(m => m.Id == n.Id) is { } mark ? mark.Provider != "" && !mark.FilterToo : n.Detected != "");

    public void AddImages(UserPolicy u, int count, DateTimeOffset now) => Today(u, now).Images += Math.Clamp(count, 0, 1000);

    public void AddSite(SiteHit h, DateTimeOffset now)
    {
        if (Config.Users.FirstOrDefault(u => u.Id == h.UserId) is not { } u) return;
        var d = Today(u, now);
        if (h.Reason is null) { if (d.Sites.Count < 300 || d.Sites.ContainsKey(h.Site)) d.Sites[h.Site] = d.Sites.GetValueOrDefault(h.Site) + 1; }
        else if (d.Blocked.Count < 300 || d.Blocked.ContainsKey(h.Site)) d.Blocked[h.Site] = h.Reason;
    }

    static void CheckMinutes(int m) { if (m is < 1 or > 7 * 1440) throw new UserError("מספר הדקות לא תקין"); }

    /// <summary>password=null משאיר את הסיסמה הקיימת.</summary>
    public void SaveUser(UserPolicy u, string? password, DateTimeOffset now)
    {
        u.DisplayName = u.DisplayName.Trim();
        if (u.DisplayName.Length is 0 or > 30) throw new UserError("צריך שם, עד 30 תווים");
        if (Config.Users.Any(o => o.Id != u.Id && o.DisplayName.Equals(u.DisplayName, StringComparison.OrdinalIgnoreCase)))
            throw new UserError("כבר יש משתמש בשם הזה");
        foreach (var r in u.Hours.Values.SelectMany(x => x))
            if (r.Start < 0 || r.End > 1440 || r.Start >= r.End) throw new UserError("טווח שעות לא תקין");
        if (u.ShabbatBefore is < 0 or > 1440 || u.ShabbatAfter is < 0 or > 1440) throw new UserError("זמני שבת: צריך מספר דקות בין 0 ל-1440");
        u.Tasks = CheckTasks(u.Tasks);
        (u.BlockedSites, u.AllowedSites) = (CheckSites(u.BlockedSites), CheckSites(u.AllowedSites));
        if (u.Sites == SiteMode.Only && u.AllowedSites.Count == 0) throw new UserError("אתרים: צריך לכתוב לפחות אתר אחד ברשימת המותרים");
        if (string.IsNullOrEmpty(password)) password = null;
        if (password is { Length: < 4 }) throw new UserError("הסיסמה צריכה לפחות 4 תווים");
        int i = Config.Users.FindIndex(o => o.Id == u.Id);
        if (i < 0 && password is null && u.Role != Role.Guest) throw new UserError("צריך לקבוע סיסמה. רק לאורח אין סיסמה");
        if (password is not null) Config.UserHashes[u.Id] = Passwords.Hash(password);
        if (u.Role == Role.Guest) Config.UserHashes.Remove(u.Id);
        if (i >= 0) Config.Users[i] = u; else Config.Users.Add(u);
        Audit(u.DisplayName, i < 0 ? "המשתמש נוסף" : password is null ? "ההגדרות עודכנו" : "ההגדרות והסיסמה עודכנו", now);
    }

    /// <summary>בודק את הסיסמה של הילד. ההאטה נספרת לכל משתמש בנפרד.</summary>
    public void CheckUser(UserPolicy u, string? password, DateTimeOffset now)
    {
        if (u.Role == Role.Guest) return;
        if (!Config.UserHashes.TryGetValue(u.Id, out var hash)) throw new UserError("עוד לא נקבעה סיסמה. ההורים צריכים לקבוע אותה בהגדרות");
        Check(password ?? "", hash, "הסיסמה שגויה", u.DisplayName, now, u.Id);
    }

    public void RemoveUser(string? id, DateTimeOffset now)
    {
        var u = ById(id);
        Forget(u);
        Audit(u.DisplayName, "המשתמש הוסר מהניהול", now);
    }

    public void Forget(UserPolicy u)
    {
        Config.Users.Remove(u);
        Config.UserHashes.Remove(u.Id);
        State.Usage.Remove(u.Id);
        State.Requests.RemoveAll(r => r.UserId == u.Id);
        State.Grants.RemoveAll(g => g.UserId == u.Id); State.Rewards.RemoveAll(r => r.UserId == u.Id);
        foreach (var l in new[] { State.Pauses, State.Locks, State.NoInternet }) l.RemoveAll(o => o.UserId == u.Id);
    }

    public void ChangeId(UserPolicy u, string id)
    {
        if (Config.UserHashes.Remove(u.Id, out var h)) Config.UserHashes[id] = h;
        if (State.Usage.Remove(u.Id, out var d)) State.Usage[id] = d;
        foreach (var g in State.Grants) if (g.UserId == u.Id) g.UserId = id;
        foreach (var r in State.Requests) if (r.UserId == u.Id) r.UserId = id;
        foreach (var r in State.Rewards) if (r.UserId == u.Id) r.UserId = id;
        foreach (var o in State.Pauses.Concat(State.Locks).Concat(State.NoInternet)) if (o.UserId == u.Id) o.UserId = id;
        u.Id = id;
    }

    public void Audit(string user, string text, DateTimeOffset now) =>
        State.Audit.Add(new() { At = now, User = user, Text = text });

    /// <summary>רישום ביומן שגם מוצג להורים כהתראה. אותה התראה לא חוזרת באותו יום.</summary>
    public void Alert(string user, string text, DateTimeOffset now)
    {
        var day = DayOf(now);
        if (!State.Audit.Any(a => a.Alert && a.User == user && a.Text == text && DayOf(a.At) == day)) State.Audit.Add(new() { At = now, User = user, Text = text, Alert = true });
    }

    /// <summary>ההתראות של השבוע האחרון, מהחדשה לישנה.</summary>
    public List<AuditEntry> Alerts(DateTimeOffset now) => State.Audit.Where(a => a.Alert && now - a.At < TimeSpan.FromDays(7)).OrderByDescending(a => a.At).Take(30).ToList();

    // תוכנות עזר שרצות ברקע ולא מעניינות את ההורים
    static readonly System.Text.RegularExpressions.Regex Helper = new("updat|crash|helper|webview|service|broker|notif|report", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>תוכנה שהילד מפעיל בפעם הראשונה. קוראים לזה לפני AddUsage. בימים הראשונים של ילד הכול חדש, ולכן שותקים.</summary>
    public void SeeNew(UserPolicy u, IEnumerable<string> apps, DateTimeOffset now)
    {
        var today = DayOf(now);
        var mine = State.Usage.GetValueOrDefault(u.Id); var other = State.OtherUsage.GetValueOrDefault(u.Id);
        var now_ = mine?.GetValueOrDefault(today)?.Apps;
        var fresh = apps.Select(PolicyEngine.NormalizeExe).Distinct().Where(a => now_?.ContainsKey(a) != true).ToList();
        if (fresh.Count == 0 || mine is null || mine.Count(d => d.Key != today && d.Value.Apps.Count > 0) < 3) return;
        fresh.RemoveAll(a => Helper.IsMatch(a) || mine.Values.Concat(other?.Values.AsEnumerable() ?? []).Any(d => d.Apps.ContainsKey(a)));
        if (fresh.Count > 0) Alert(u.DisplayName, "תוכנה חדשה: " + string.Join(", ", fresh.Take(5).Select(AppName).Distinct()), now);
    }

    /// <summary>רושם ביומן אם שעון המחשב הוזז לאחור.</summary>
    public void GuardClock(DateTimeOffset now)
    {
        if (now.AddMinutes(5) < State.LastSeen)
            Alert("מערכת", "שעון המחשב הוזז לאחור", now);
        State.LastSeen = now;
    }

    public void Prune(DateTimeOffset now)
    {
        var limit = now.AddDays(-Config.RetentionDays);
        var key = PolicyEngine.DayKey(TimeZoneInfo.ConvertTime(limit, Zone).DateTime);
        foreach (var days in State.Usage.Values)
            foreach (var d in days.Keys.Where(k => string.CompareOrdinal(k, key) < 0).ToList()) days.Remove(d);
        State.Audit.RemoveAll(a => a.At < limit);
        State.Requests.RemoveAll(r => r.At < now.AddDays(r.Task == "" ? -1 : -7));      // על משימה אפשר לאשר גם אחרי כמה ימים
        var used = DayOf(now.AddDays(-8));                      // נחוץ לחישוב השבועי
        State.Rewards.RemoveAll(r => string.CompareOrdinal(r.Day, key) < 0 || r.UsedDay != "" && string.CompareOrdinal(r.UsedDay, used) < 0);
        State.Grants.RemoveAll(g => g.Until < now);
        foreach (var l in new[] { State.Pauses, State.Locks, State.NoInternet }) l.RemoveAll(o => o.Until < now);
    }

    public static string KindName(GrantKind k) => k switch
    { GrantKind.Time => "תוספת זמן", GrantKind.App => "תוכנה", GrantKind.Site => "אתר", GrantKind.Images => "הצגת תמונות", _ => "אינטרנט" };
    /// <summary>מה הילד רואה כשנגמר הזמן והוא נשאר מחובר.</summary>
    public string TimeUpText(UserPolicy u)
    {
        var apps = string.Join(", ", u.TimeUpList.Select(AppName));
        return "הזמן נגמר." + (u.TimeUpNoInternet ? " האינטרנט מנותק." : "") + u.TimeUpApps switch
        { TimeUpApps.Only => apps == "" ? " אי אפשר לפתוח תוכנות." : $" אפשר להשתמש רק ב: {apps}.", TimeUpApps.Except when apps != "" => $" התוכנות האלה סגורות: {apps}.", _ => "" };
    }
    /// <summary>רשימת התוכנות המותקנות, אחרי סריקה.</summary>
    public void SetApps(Dictionary<string, string> found) => State.Apps = found.Take(600).ToDictionary(x => PolicyEngine.NormalizeExe(x.Key), x => Cut(x.Value, 80));
    /// <summary>תוכנה שהופעלה ואין לה קיצור דרך, למשל משחק של Steam: זוכרים את השם שרשום בה.</summary>
    public void SeeApp(string exe, string title)
    {
        exe = PolicyEngine.NormalizeExe(exe);
        if (title.Trim() is { Length: > 0 } t && !State.Apps.ContainsKey(exe) && !State.SeenApps.ContainsKey(exe) && State.SeenApps.Count < 300) State.SeenApps[exe] = Cut(t, 80);
    }
    internal static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}

/// <summary>שגיאה שמותר להציג למשתמש כמו שהיא.</summary>
public class UserError(string message) : Exception(message);
