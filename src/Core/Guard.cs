namespace FamilyGuard.Core;

/// <summary>הלב: יודע מי נכנס במסך הכניסה, אוכף עליו את ההגדרות שלו, ומטפל בבקשות מהמסך.</summary>
public class Guard(Family family, IPlatform os, Action saveConfig, Action saveState, Action<string>? log = null)
{
    /// <summary>מזהה הכניסה של ההורים, עם סיסמת ההורים.</summary>
    public const string ParentId = "parent";

    /// <summary>מצב של מסך אחד (התחברות Windows). מי שמחובר נשמר רק בזיכרון: אחרי הפעלה מחדש נכנסים שוב.</summary>
    class Live
    {
        public string WindowsUser = "", Theme = "clean";
        public string? UserId, Message;
        public int? LastLeft;
        public DateTimeOffset LastPoll, LastStart, UiMissingSince;
        public bool? NetBlocked, TaskBlocked;
        public bool Limited, Homework;
        /// <summary>מה הופעל עכשיו בסינון האתרים. null = כלום.</summary>
        public string? SitesKey; public DateTimeOffset SitesRetry;
        /// <summary>מתי המסך דיווח שהסתרת התמונות פועלת, ומה הוא אמר.</summary>
        public DateTimeOffset ImagesSeen, ImagesSince; public string? ImagesText;
        public readonly List<(BlockedSite Site, DateTimeOffset At)> Blocked = new();
        public readonly List<string> Notices = new();
        public readonly Dictionary<string, DateTimeOffset> AppNotice = new();
    }

    // סגירה של אלה מפילה את Windows או את שולחן העבודה
    static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    { "explorer.exe", "csrss.exe", "winlogon.exe", "wininit.exe", "dwm.exe", "svchost.exe", "sihost.exe", "lsass.exe",
      "services.exe", "smss.exe", "fontdrvhost.exe", "ctfmon.exe", "logonui.exe", "familyguard.app.exe", "familyguard.service.exe" };

    readonly object _lock = new();
    readonly Dictionary<int, Live> _live = new();
    DateTimeOffset _lastSave, _lastPrune;
    bool _displayOn = true;

    Live Of(int session, string windowsUser)
    {
        // מספר ההתחברות עבר לחשבון Windows אחר: מתחילים מחדש, בלי לרשת את מי שהיה מחובר
        if (!_live.TryGetValue(session, out var l) || !l.WindowsUser.Equals(windowsUser, StringComparison.OrdinalIgnoreCase))
            _live[session] = l = new() { WindowsUser = windowsUser };
        return l;
    }

    UserPolicy? UserOf(Live l) => family.Config.Users.FirstOrDefault(u => u.Id == l.UserId);
    /// <summary>ההגדרות שחלות עכשיו: אם הילד נכנס לשיעורי בית, עם המצב הזה דלוק.</summary>
    static UserPolicy? Active(Live l, UserPolicy? u) => l.Homework && u is { CanChooseHomework: true } ? u.InHomework() : u;
    bool SignedIn(Live l) => l.UserId == ParentId || UserOf(l) is not null;
    bool Unlimited(Live l) => l.UserId == ParentId || UserOf(l)?.Role == Role.Parent;

    void SignOut(Live l, string? message, string audit, DateTimeOffset now)
    {
        if (l.UserId is null) return;
        family.Audit(l.UserId == ParentId ? "הורים" : UserOf(l)?.DisplayName ?? "", audit, now);
        (l.UserId, l.Message, l.LastLeft, l.Homework) = (null, message, null, false);
        l.Notices.Clear(); l.Blocked.Clear();
    }

    // ---------- ניטור ----------

    public void Tick(DateTimeOffset now, TimeSpan elapsed)
    {
        lock (_lock)
        {
            if (!family.IsSetUp) return;            // לפני הגדרה ראשונה לא נוגעים בכלום
            family.GuardClock(now);
            var sessions = os.ActiveSessions();
            // התנתקו מ-Windows או החליפו חשבון: לא נשארים מחוברים ברקע
            foreach (var id in _live.Keys.Except(sessions.Select(s => s.Id)).ToList())
            { SignOut(_live[id], null, "יציאה מ-Windows", now); SetSites(_live[id], null, now); _live.Remove(id); }
            Try("sites", () => CollectSites(now)); Try("images", () => CheckImages(sessions, now));
            foreach (var s in sessions) Try("session", () => TickSession(s, now, elapsed));
            if (now - _lastPrune > TimeSpan.FromHours(6) || now < _lastPrune) { family.Prune(now); _lastPrune = now; }
            if (now - _lastSave > TimeSpan.FromMinutes(1) || now < _lastSave) { saveState(); _lastSave = now; }
        }
    }

    /// <summary>המחשב חזר משינה.</summary>
    public void Resumed(DateTimeOffset now) { lock (_lock) Away("חזרה ממצב שינה", now); }

    public void DisplayChanged(bool on, DateTimeOffset now)
    {
        lock (_lock)
        {
            _displayOn = on;
            if (!on) Away("המסך כבה", now);
        }
    }

    void Away(string why, DateTimeOffset now)
    {
        if (!family.Config.SignOutOnAway) return;
        foreach (var l in _live.Values) SignOut(l, null, $"יציאה: {why}", now);
    }

    void Try(string what, Action a) { try { a(); } catch (Exception e) { log?.Invoke($"{what}: {e}"); } }

    void TickSession(Session s, DateTimeOffset now, TimeSpan elapsed)
    {
        var live = Of(s.Id, s.User);
        if (s.Locked && family.Config.SignOutOnAway) SignOut(live, null, "יציאה: Windows ננעל", now);

        var u = Active(live, UserOf(live));
        var d = u is null ? null : family.Evaluate(u, now);
        if (d is { Allowed: false }) { SignOut(live, d.Reason, $"יציאה: {d.Reason}", now); u = null; d = null; }

        ApplyAccount(live, d, now);
        if (!s.Locked) KeepUi(s, live, now);
        if (u is null || d is null || Unlimited(live) || s.Locked || !_displayOn) return;   // מסך כבוי או נעול לא נספר

        Warn(s, live, d, now);
        var procs = os.Processes(s.Id);
        foreach (var p in procs)
        {
            if (Critical.Contains(PolicyEngine.NormalizeExe(p.Exe))) continue;
            var name = Names(p).FirstOrDefault(n => Reason(u, n, p, now) is not null);
            if (name is null) continue;
            Try("kill", () => os.Kill(p.Pid));
            if (!live.AppNotice.TryGetValue(name, out var last) || now - last > TimeSpan.FromMinutes(1))
            {
                live.AppNotice[name] = now;
                Notify(s, live, $"{family.AppName(p.Exe)}: {Reason(u, name, p, now)}", now);
                family.Audit(u.DisplayName, $"נחסמה תוכנה: {family.AppName(p.Exe)} ({p.Exe})", now);
                var tries = $"נחסמה תוכנה: {family.AppName(p.Exe)} ({p.Exe})"; var day = family.DayOf(now);
                if (family.State.Audit.Count(a => a.User == u.DisplayName && a.Text == tries && family.DayOf(a.At) == day) >= 3)
                    family.Alert(u.DisplayName, $"ניסיונות חוזרים לפתוח תוכנה חסומה: {family.AppName(p.Exe)}", now);
            }
        }
        foreach (var p in procs) if (!p.System && p.Title is { } t) family.SeeApp(p.Exe, t);
        family.SeeNew(u, procs.Where(p => !p.System && p.Title is not null).Select(p => p.Exe), now);
        family.AddUsage(u, elapsed.TotalMinutes, procs.Where(p => !p.System).Select(p => p.Exe), now);
    }

    /// <summary>אינטרנט ומנהל המשימות לפי מי שמחובר. כשאף אחד לא מחובר, שניהם חסומים.</summary>
    void ApplyAccount(Live l, Decision? d, DateTimeOffset now)
    {
        var u = Active(l, UserOf(l));
        var rules = u is null || d is not { Allowed: true } || Unlimited(l) ? null : SiteRules.For(u, d, PolicyEngine.GrantedSites(family.State, u.Id, now), family.Filtered(os.Network));
        SetSites(l, rules, now);
        // "רק האתרים האלה" בלי סינון שעובד היה פותח הכול, ולכן אז חוסמים
        bool onlyFailed = rules is { Only: true, Open: false } && (l.SitesKey is null || os.SiteProblem is not null);
        bool net = !SignedIn(l) || (!Unlimited(l) && (d is { Internet: false, SitesOnly: false } || onlyFailed));
        if (l.NetBlocked != net) Try("internet", () => { os.SetInternetBlocked(l.WindowsUser, net); l.NetBlocked = net; });
        bool task = !Unlimited(l);
        if (l.TaskBlocked != task) Try("taskmgr", () => { os.SetTaskManagerBlocked(l.WindowsUser, task); l.TaskBlocked = task; });
    }

    void SetSites(Live l, SiteRules? rules, DateTimeOffset now)
    {
        if (l.SitesKey == rules?.Key || now < l.SitesRetry) return;
        l.SitesRetry = now.AddSeconds(30);              // לא הצליח? מנסים שוב בעוד חצי דקה
        Try("sites", () => { os.SetSites(l.WindowsUser, rules); (l.SitesKey, l.SitesRetry) = (rules?.Key, default); });
    }

    string? _siteProblem;
    void CollectSites(DateTimeOffset now)
    {
        if (os.SiteProblem != _siteProblem && (_siteProblem = os.SiteProblem) is { } p) family.Alert("מערכת", "סינון האתרים לא פועל: " + p, now);
        foreach (var h in os.TakeSites())
        {
            family.AddSite(h, now);
            if (h.Reason is null) continue;
            foreach (var l in _live.Values.Where(l => l.UserId == h.UserId)) { l.Blocked.RemoveAll(b => b.Site.Site == h.Site); l.Blocked.Insert(0, (new(h.Site, h.Reason), now)); }
        }
        foreach (var l in _live.Values) l.Blocked.RemoveAll(b => now - b.At > TimeSpan.FromMinutes(10) || now < b.At);
    }

    /// <summary>המסך הוא שמסתיר תמונות. לא דיווח שהוא עושה את זה? ההורים צריכים לדעת.</summary>
    void CheckImages(IReadOnlyList<Session> sessions, DateTimeOffset now)
    {
        string? bad = null;
        foreach (var s in sessions)
        {
            if (!_live.TryGetValue(s.Id, out var l)) continue;
            if (s.Locked || !_displayOn || Active(l, UserOf(l)) is not { } u || PolicyEngine.Images(u, family.State, now) == ImageLevel.Off) { l.ImagesSince = default; l.ImagesText = null; continue; }
            if (l.ImagesSince == default || l.ImagesSince > now) l.ImagesSince = now;
            var last = l.ImagesSeen > l.ImagesSince ? l.ImagesSeen : l.ImagesSince;
            bad ??= l.ImagesText ?? (now - last > TimeSpan.FromSeconds(60) ? "הבדיקה הפסיקה לדווח. נסו להפעיל מחדש את המחשב" : null);
        }
        if (bad != ImageProblem && (ImageProblem = bad) is not null) family.Alert("מערכת", "הסתרת התמונות לא פועלת: " + bad, now);
    }
    public string? ImageProblem { get; private set; }

    public NetworkInfo? Network => os.Network;
    public string? SiteProblem => os.SiteProblem;

    /// <summary>המסך חייב לפעול. נסגר? מפעילים שוב. לא עולה, ואף אחד לא מחובר? מחזירים למסך של Windows.</summary>
    void KeepUi(Session s, Live l, DateTimeOffset now)
    {
        if (HasUi(l, now)) { l.UiMissingSince = default; return; }
        if (l.UiMissingSince == default) l.UiMissingSince = now;
        if (now - l.LastStart > TimeSpan.FromSeconds(10)) { l.LastStart = now; Try("ui", () => os.StartUi(s.Id)); }
        // בחשבון מנהל לא מנתקים לעולם, כדי שתקלה במסך לא תנעל את ההורים בחוץ
        if (!SignedIn(l) && !s.IsAdmin && now - l.UiMissingSince > TimeSpan.FromSeconds(45)) { l.UiMissingSince = default; os.Disconnect(s.Id); }
    }

    string? Reason(UserPolicy u, string name, Proc p, DateTimeOffset now)
    {
        // במצב שיעורי בית לא סוגרים רכיבי Windows, אלא אם ההורה חסם אותם במפורש
        if (p.System && !Blacklist(u).Any(a => PolicyEngine.NormalizeExe(a) == PolicyEngine.NormalizeExe(name))) return null;
        return family.AppBlockReason(u, name, now);
    }

    static IEnumerable<string> Blacklist(UserPolicy u) => u.Apps.Select(a => a.Exe).Concat(u.TimeUpApps == TimeUpApps.Except ? u.TimeUpList : []);

    /// <summary>שם הקובץ, וגם השם המקורי שבתוכו, כדי ששינוי שם לא יעקוף חסימה מפורשת.</summary>
    IEnumerable<string> Names(Proc p)
    {
        yield return p.Exe;
        if (p.OriginalName is { Length: > 0 } o && family.Config.Users.SelectMany(Blacklist)
                .Any(a => PolicyEngine.NormalizeExe(a) == PolicyEngine.NormalizeExe(o))) yield return o;
    }

    void Warn(Session s, Live live, Decision d, DateTimeOffset now)
    {
        if (d.Limited && !live.Limited) Notify(s, live, family.TimeUpText(UserOf(live)!), now);
        live.Limited = d.Limited;
        if (!d.Limited && d.MinutesLeft is { } left)
        {
            // אזהרה אחת לכל סף, גם אם כמה ספים נחצו יחד
            var hit = family.Config.WarnMinutes.Where(w => left <= w && (live.LastLeft is null || live.LastLeft > w)).DefaultIfEmpty(0).Min();
            if (hit > 0) Notify(s, live, left == 1 ? "נשארה דקה אחת. כדאי לשמור את העבודה" : $"נשארו {left} דקות. כדאי לשמור את העבודה", now);
        }
        live.LastLeft = d.MinutesLeft;
    }

    static bool HasUi(Live l, DateTimeOffset now) => (now - l.LastPoll).Duration() < TimeSpan.FromSeconds(10);

    void Notify(Session s, Live live, string text, DateTimeOffset now)
    {
        if (HasUi(live, now)) live.Notices.Add(text);
        else os.ShowMessage(s.Id, text);            // המסך שלנו נסגר? Windows יציג את ההודעה
    }

    // ---------- בקשות מהמסך ----------

    /// <param name="session">נקבע לפי Windows, לא לפי מה שהמסך טוען.</param>
    public Response Handle(Request r, int session, string windowsUser, bool isAdmin, DateTimeOffset now)
    {
        lock (_lock)
        {
            try { return Dispatch(r, Of(session, windowsUser), isAdmin, now); }
            catch (UserError e) { saveState(); return Response.Fail(e.Message); }
            catch (Exception e) { log?.Invoke($"{r.Cmd}: {e}"); return Response.Fail("אירעה תקלה. הפרטים נשמרו ביומן התוכנה"); }
        }
    }

    Response Dispatch(Request r, Live live, bool admin, DateTimeOffset now)
    {
        var me = UserOf(live);
        var who = me?.DisplayName ?? "מסך הכניסה";
        switch (r.Cmd)
        {
            case "status": return new() { Status = StatusOf(live, me, admin, now) };
            case "login": return Login(r, live, now);
            case "logout": SignOut(live, null, "יציאה", now); saveState(); return new();
            case "request":
                me ??= ByPassword(r, now);
                family.AddRequest(me, r.Kind, r.Value ?? "", r.Text ?? "", now, r.Minutes);
                saveState(); return new();
            case "taskdone": family.TaskDone(me ?? throw new UserError("צריך להיכנס קודם"), r.Value, now); saveState(); return new();
            case "usereward": family.UseReward(me ?? ByPassword(r, now), r.Value, now); live.LastLeft = null; saveState(); return new();
            case "images":                          // המסך מדווח: הבדיקה פועלת, כמה הוסתרו, ומה התקלה אם יש
                if (me is null || PolicyEngine.Images(me, family.State, now) == ImageLevel.Off) return new();
                (live.ImagesSeen, live.ImagesText) = (now, string.IsNullOrWhiteSpace(r.Text) ? null : r.Text.Trim()[..Math.Min(200, r.Text.Trim().Length)]);
                family.AddImages(me, r.Minutes, now); return new();
            case "homework":                        // מעבר לשיעורי בית ובחזרה, בלי לצאת
                if (me is not { CanChooseHomework: true }) throw new UserError("ההורים עוד לא בחרו תוכנות לשיעורי בית");
                if (r.On == live.Homework) return new();
                if (family.Evaluate(r.On ? me.InHomework() : me, now) is { Allowed: false } no) throw new UserError(no.Reason);
                (live.Homework, live.LastLeft, live.Limited) = (r.On, null, false);
                family.Audit(who, r.On ? "מעבר לשיעורי בית" : "סיום שיעורי בית", now);
                ApplyAccount(live, family.Evaluate(Active(live, me)!, now), now);
                saveState(); return new();
            case "setup":
                if (!admin) throw new UserError("את ההגדרה הראשונה עושים מחשבון Windows שהוא מנהל המחשב");
                var code = family.SetUp(r.NewPassword ?? "", now);
                live.UserId = ParentId;             // ההורה ממשיך ישר להגדרת הילדים
                Save(); return new() { Text = code };
            case "recover":
                var next = family.Recover(r.Value, r.NewPassword ?? "", who, now);
                Save(); return new() { Text = next };
        }

        family.RequireParent(r.Password, who, now);
        switch (r.Cmd)
        {
            case "view": if (AppsWanted.CurrentCount == 0) AppsWanted.Release(); break;
            case "grant": family.Grant(r.UserId ?? me?.Id ?? "", r.Kind, r.Value ?? "", r.Minutes, now); break;
            case "deny": family.State.Requests.RemoveAll(q => q.Id == r.Value); break;
            case "reward":
                var w = family.GiveReward(r.Value, now);
                foreach (var l in _live.Values.Where(l => l.UserId == w.UserId)) l.Notices.Add(RewardText(w));
                break;
            case "unreward": family.DropReward(r.Value, now); break;
            case "allowsite": family.KeepSite(r.UserId ?? "", r.Value ?? "", true, now); break;
            case "blocksite": family.KeepSite(r.UserId ?? "", r.Value ?? "", false, now); break;
            case "network": family.MarkNetwork(r.UserId, r.Text, r.Value, r.On, now); break;
            case "pause": family.SetOverride(family.State.Pauses, r.UserId ?? "*", r.Minutes, "השהיית חסימות", now); break;
            case "lock": family.SetOverride(family.State.Locks, r.UserId ?? "*", r.Minutes, "נעילה", now); break;
            case "nonet": family.SetOverride(family.State.NoInternet, r.UserId ?? "*", r.Minutes, "ניתוק אינטרנט", now); break;
            case "saveuser": family.SaveUser(r.User ?? throw new UserError("חסרים פרטי משתמש"), r.NewPassword, now); break;
            case "removeuser": family.RemoveUser(r.UserId, now); break;
            case "familyaccount": os.CreateFamilyAccount(CheckAccountName(r.Value)); family.Audit("הורים", $"נוצר חשבון Windows משפחתי: {r.Value}", now); break;
            case "warn":
                family.Config.WarnMinutes = (r.Warn ?? []).Where(m => m is > 0 and <= 120).Distinct().OrderDescending().ToList();
                break;
            case "alertsseen": family.State.AlertsSeen = now; break;
            case "city": family.Config.City = Shabbat.Find(r.Value).Name; break;
            case "away": family.Config.SignOutOnAway = r.On; break;
            case "parentpassword": family.SetPassword(r.NewPassword ?? ""); family.Alert("הורים", "סיסמת ההורים הוחלפה", now); break;
            default: throw new UserError("פקודה לא מוכרת");
        }
        if (r.Cmd != "view") Save();
        return new() { Parent = ViewOf(admin) };
    }

    Response Login(Request r, Live live, DateTimeOffset now)
    {
        if (r.UserId == ParentId)
        {
            family.RequireParent(r.Password, "מסך הכניסה", now);
            (live.UserId, live.Message, live.Homework) = (ParentId, null, false);
            family.Audit("הורים", "כניסה", now);
        }
        else
        {
            var u = family.ById(r.UserId);
            family.CheckUser(u, r.Password, now);
            if (r.On && !u.CanChooseHomework && !u.HomeworkMode) throw new UserError("ההורים עוד לא בחרו תוכנות לשיעורי בית");
            bool homework = r.On && u.CanChooseHomework;
            var d = family.Evaluate(homework ? u.InHomework() : u, now);
            if (!d.Allowed) return new() { Ok = false, Denied = true, Error = d.Reason, Rewards = Rewards(u) };
            (live.UserId, live.Message, live.LastLeft, live.Limited, live.Theme, live.Homework) = (u.Id, null, null, false, u.Theme, homework);
            family.Audit(u.DisplayName, homework ? "כניסה לשיעורי בית" : "כניסה", now);
        }
        // מיד, בלי לחכות לסיבוב הבא
        ApplyAccount(live, Active(live, UserOf(live)) is { } x ? family.Evaluate(x, now) : null, now);
        saveState();
        return new();
    }

    /// <summary>ממסך הכניסה, אחרי שנגמר הזמן: מזדהים בסיסמה.</summary>
    UserPolicy ByPassword(Request r, DateTimeOffset now) { var u = family.ById(r.UserId); family.CheckUser(u, r.Password, now); return u; }
    List<RewardInfo> Rewards(UserPolicy u) => family.Unused(u).Select(r => new RewardInfo(r.Id, r.Text, r.Minutes)).ToList();
    static string RewardText(Reward r) => $"כל הכבוד! ההורים אישרו: {r.Text}. קיבלת {r.Minutes} דקות, ואפשר להשתמש בהן מתי שתרצו";

    void Save() { saveConfig(); saveState(); }

    static string CheckAccountName(string? n)
    {
        n = n?.Trim() ?? "";
        if (n.Length is 0 or > 20 || n.IndexOfAny("\"/\\[]:;|=,+*?<>@".ToCharArray()) >= 0 || n.All(c => c is '.' or ' '))
            throw new UserError("השם צריך להיות עד 20 תווים, בלי סימנים מיוחדים");
        return n;
    }

    Status StatusOf(Live live, UserPolicy? me, bool admin, DateTimeOffset now)
    {
        live.LastPoll = now;
        var st = new Status
        {
            NeedsSetup = !family.IsSetUp, IsAdmin = admin, Theme = live.Theme, WarnMinutes = family.Config.WarnMinutes,
            DisplayName = me?.DisplayName ?? "הורים", NeedsLogin = family.IsSetUp && !SignedIn(live), LoginMessage = live.Message
        };
        if (st.NeedsLogin)
            st.LoginUsers = family.Config.Users.Select(u => new LoginUser(u.Id, u.DisplayName, u.Role != Role.Guest, u.CanChooseHomework)).ToList();
        st.Notices.AddRange(live.Notices);
        live.Notices.Clear();
        if (me is null) return st;
        (st.HomeworkOffer, st.HomeworkChosen) = (me.CanChooseHomework && !live.Homework, me.CanChooseHomework && live.Homework);
        me = Active(live, me)!;
        var d = family.Evaluate(me, now);
        (st.Managed, st.Theme, st.MinutesLeft, st.Paused, st.Internet) = (me.Role != Role.Parent, me.Theme, d.MinutesLeft, d.Paused, d.Internet);
        st.SitesOnly = d.SitesOnly; st.BlockedSites = live.Blocked.Take(8).Select(b => b.Site).ToList();
        st.Limited = d.Limited ? family.TimeUpText(me) : null;
        if (me is { HomeworkMode: true, Role: not Role.Parent } && d is { Paused: false, Limited: false }) st.Homework = "מצב שיעורי בית" + (me.HomeworkCounts ? "" : ". הזמן לא נספר");
        st.UsedToday = family.UsedToday(me, now);
        (st.Images, st.HidesImages) = (PolicyEngine.Images(me, family.State, now), me.Role != Role.Parent && me.Images != ImageLevel.Off);
        st.RequestPending = family.State.Requests.Any(q => q.UserId == me.Id && q.Task == "");
        (st.Tasks, st.Rewards) = (me.Tasks.Select(t => new TaskInfo(t.Id, t.Name, t.Minutes, family.TaskState(me, t, now))).ToList(), Rewards(me));
        return st;
    }

    ParentView ViewOf(bool admin) => Json.From<ParentView>(Json.To(new ParentView
    {
        Users = family.Config.Users, WarnMinutes = family.Config.WarnMinutes, State = family.State,
        SignOutOnAway = family.Config.SignOutOnAway, City = family.Config.City, Networks = family.Config.Networks, Network = os.Network, SiteProblem = os.SiteProblem, ImageProblem = ImageProblem, WithPassword = family.Config.UserHashes.Keys.ToList(), WindowsIsAdmin = admin, Cloud = Cloud?.Info
    }));                                            // עותק, כדי שהשליחה לא תתנגש עם הניטור

    /// <summary>ההורים פתחו את ההגדרות: כדאי לסרוק שוב את התוכנות המותקנות.</summary>
    public readonly SemaphoreSlim AppsWanted = new(0, 1);
    public void SetApps(Dictionary<string, string> found) { lock (_lock) family.SetApps(found); }

    // ---------- סנכרון ----------

    public CloudSync? Cloud { get; set; }

    public T Sync<T>(Func<Family, T> f) { lock (_lock) return f(family); }
    public void Sync(Action<Family> f) { lock (_lock) { f(family); Save(); } }

    /// <summary>מי מחובר עכשיו במחשב הזה, להצגה בטלפון.</summary>
    public string SignedInNames() => string.Join(", ", _live.Values.Where(SignedIn).Select(l => l.UserId == ParentId ? "הורים" : UserOf(l)!.DisplayName));

    /// <summary>שינוי שהגיע מהטלפון או ממחשב אחר: מספרים לילד על תשובה לבקשה שלו.</summary>
    internal void OnRemote(string path, string? json, string? before)
    {
        if (path.StartsWith("rewards/") && json is not null && before is null && Json.From<Reward>(json) is { UsedDay: "" } w)
            foreach (var l in _live.Values.Where(l => l.UserId == w.UserId)) l.Notices.Add(RewardText(w));
        if (!path.StartsWith("grants/") || json is null || before is not null) return;
        var g = Json.From<Grant>(json);
        if (g.Until <= DateTimeOffset.UtcNow || family.Config.Users.FirstOrDefault(u => u.Id == g.UserId) is not { } user) return;
        var text = $"ההורים אישרו: {Family.KindName(g.Kind)} {(g.Kind == GrantKind.App ? family.AppName(g.Value) : g.Value)} עד {TimeZoneInfo.ConvertTime(g.Until, family.Zone):HH:mm}";
        foreach (var l in _live.Values)
            if (l.UserId == g.UserId) l.Notices.Add(text);
            else if (l.UserId is null) l.Message = $"{user.DisplayName}, {text}";
    }

    /// <summary>פקודות שמחכות לרשת, ולכן לא רצות בתוך הנעילה.</summary>
    public async Task<Response> HandleAsync(Request r, int session, string windowsUser, bool isAdmin, DateTimeOffset now, CancellationToken ct)
    {
        if (r.Cmd is not ("cloudlink" or "cloudunlink")) return Handle(r, session, windowsUser, isAdmin, now);
        Response View() => Handle(new() { Cmd = "view", Password = r.Password }, session, windowsUser, isAdmin, now);
        var ok = View();                            // קודם סיסמת הורים
        if (!ok.Ok) return ok;
        try
        {
            if (Cloud is null) throw new UserError("הסנכרון לא זמין");
            if (r.Cmd == "cloudlink") await Cloud.Link(r.Value ?? "", r.Text ?? "", ct); else await Cloud.Unlink(ct);
            return View();
        }
        catch (UserError e) { return Response.Fail(e.Message); }
        catch (Exception e) { log?.Invoke($"{r.Cmd}: {e}"); return Response.Fail("אירעה תקלה בסנכרון. הפרטים נשמרו ביומן התוכנה"); }
    }

    public void SaveNow() { lock (_lock) saveState(); }
}
