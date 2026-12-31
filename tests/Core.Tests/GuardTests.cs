using FamilyGuard.Core;

public class GuardTests
{
    class FakeOs : IPlatform
    {
        public List<Session> S = []; public List<Proc> P = []; public List<int> Killed = [], Gone = [], Started = [];
        public List<string> Msg = [], Created = []; public Dictionary<string, bool> Net = [], Task = [];
        public IReadOnlyList<Session> ActiveSessions() => S;
        public IReadOnlyList<Proc> Processes(int s) => P;
        public void Kill(int pid) => Killed.Add(pid);
        public void Disconnect(int s) => Gone.Add(s);
        public void ShowMessage(int s, string t) => Msg.Add(t);
        public void SetInternetBlocked(string u, bool b) => Net[u] = b;
        public void SetTaskManagerBlocked(string u, bool b) => Task[u] = b;
        public Dictionary<string, SiteRules?> Sites = []; public List<SiteHit> Hits = []; public bool SitesFail;
        public void SetSites(string u, SiteRules? r) { if (SitesFail) throw new IOException("port"); Sites[u] = r; }
        public string? SiteProblem { get; set; }
        public IReadOnlyList<SiteHit> TakeSites() { var h = Hits; Hits = []; return h; }
        public NetworkInfo? Network { get; set; }
        public void StartUi(int s) => Started.Add(s);
        public void CreateFamilyAccount(string n) => Created.Add(n);
    }

    readonly FakeOs os = new(); readonly Family f; readonly Guard g;
    DateTimeOffset now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
    readonly UserPolicy dan = new() { Id = "dan", DisplayName = "דן" }, noa = new() { Id = "noa", DisplayName = "נועה", InternetEnabled = false },
        guest = new() { Id = "g", DisplayName = "אורח", Role = Role.Guest };

    public GuardTests()
    {
        f = new(new() { TimeZoneId = "UTC" }, new());
        g = new(f, os, () => { }, () => { });
        f.SetUp("secret1", now); f.Config.TimeZoneId = "UTC";
        f.SaveUser(dan, "1111", now); f.SaveUser(noa, "2222", now); f.SaveUser(guest, null, now);
        os.S.Add(new(1, "Family", false, false));
    }
    /// <summary>ui=false: המסך נסגר ולא שואל את השירות.</summary>
    void Run(double seconds, bool ui = true, List<string>? notices = null)
    {
        for (double t = 0; t < seconds; t += 5)
        {
            if (ui) { var p = Poll().Notices; notices?.AddRange(p); }
            g.Tick(now, TimeSpan.FromSeconds(5)); now = now.AddSeconds(5);
        }
    }
    Response Send(Request r, int session = 1, string win = "Family", bool admin = false) => g.Handle(r, session, win, admin, now);
    Status Poll(int s = 1, string win = "Family") => Send(new() { Cmd = "status" }, s, win).Status!;
    Response Login(string id, string? pw, int s = 1, string win = "Family") => Send(new() { Cmd = "login", UserId = id, Password = pw }, s, win);

    [Fact] public void LoginScreen_ChildPasswordGuestAndParent()
    {
        Run(5); var st = Poll();
        Assert.True(st.NeedsLogin); Assert.Equal(["דן", "נועה", "אורח"], st.LoginUsers.Select(u => u.Name));
        Assert.True(os.Net["Family"]); Assert.True(os.Task["Family"]);     // אף אחד לא מחובר = הכול חסום
        Assert.False(Login("dan", "2222").Ok); Assert.True(Poll().NeedsLogin);
        Assert.True(Login("dan", "1111").Ok); Assert.False(Poll().NeedsLogin); Assert.Equal("דן", Poll().DisplayName);
        Assert.False(os.Net["Family"]); Assert.True(os.Task["Family"]);
        Send(new() { Cmd = "logout" }); Assert.True(Poll().NeedsLogin);
        Assert.True(Login("g", null).Ok); Send(new() { Cmd = "logout" });
        Assert.False(Login("parent", "1111").Ok);
        Assert.True(Login("parent", "secret1").Ok); Assert.False(Poll().Managed); Assert.False(os.Task["Family"]);
        Assert.False(Login("nobody", "").Ok);
    }

    [Fact] public void SameWindowsAccount_EachChildHasOwnRulesAndTime()
    {
        dan.DailyMinutes[0] = 60; noa.DailyMinutes[0] = 60;
        Login("dan", "1111"); Run(600); Send(new() { Cmd = "logout" });
        Login("noa", "2222"); Assert.True(os.Net["Family"]); Run(300);
        Assert.Equal(10, f.UsedToday(dan, now), 3); Assert.Equal(5, f.UsedToday(noa, now), 3);
    }

    [Fact] public void NoTimeCountedOnLoginScreen() { Run(300); Assert.Empty(f.State.Usage); }

    [Fact] public void WarnsAtFiveAndOne_ThenBackToLoginScreen()
    {
        dan.DailyMinutes[0] = 6; Login("dan", "1111");
        var notices = new List<string>(); Run(355, notices: notices);
        Assert.Equal(2, notices.Count); Assert.False(Poll().NeedsLogin);
        Run(15); Assert.True(Poll().NeedsLogin); Assert.Equal("הזמן היומי נגמר", Poll().LoginMessage);
        var r = Login("dan", "1111"); Assert.True(r.Denied); Assert.True(Poll().NeedsLogin);
        Assert.False(Login("dan", "bad").Denied);                          // בלי סיסמה לא מגלים כלום
        Assert.True(Send(new() { Cmd = "request", UserId = "dan", Password = "1111", Text = "רק לסיים" }).Ok);
        Assert.False(Send(new() { Cmd = "request", UserId = "noa", Password = "1111" }).Ok);
        Assert.Single(f.State.Requests);
        Assert.True(Send(new() { Cmd = "grant", UserId = "dan", Password = "secret1", Minutes = 30 }).Ok);
        Assert.True(Login("dan", "1111").Ok); Run(60); Assert.False(Poll().NeedsLogin);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void SleepScreenOffAndLock_FollowTheSetting(bool signOut)
    {
        Assert.True(Send(new() { Cmd = "away", Password = "secret1", On = signOut }).Ok);
        Login("dan", "1111"); g.Resumed(now); Assert.Equal(signOut, Poll().NeedsLogin);
        Login("dan", "1111"); g.DisplayChanged(false, now); g.DisplayChanged(true, now); Assert.Equal(signOut, Poll().NeedsLogin);
        Login("dan", "1111"); os.S = [new(1, "Family", false, true)]; Run(5); Assert.Equal(signOut, Poll().NeedsLogin);
    }

    [Fact] public void ScreenOffOrLockedDoesNotCount()
    {
        f.Config.SignOutOnAway = false; Login("dan", "1111");
        g.DisplayChanged(false, now); Run(60); Assert.Equal(0, f.UsedToday(dan, now));
        g.DisplayChanged(true, now); Run(60); Assert.Equal(1, f.UsedToday(dan, now), 3);
        os.S = [new(1, "Family", false, true)]; Run(60); Assert.Equal(1, f.UsedToday(dan, now), 3);
    }

    [Fact] public void ClosedUiIsRestarted_AndUnusableWithoutIt()
    {
        Run(30, ui: false); Assert.True(os.Started.Count >= 2); Assert.Empty(os.Gone);
        Run(60, ui: false); Assert.NotEmpty(os.Gone);
        os.Gone.Clear(); os.S = [new(2, "Mom", true, false)]; Run(300, ui: false); Assert.Empty(os.Gone);  // מנהל לא ננעל בגלל תקלה
    }

    [Fact] public void SessionNumberReusedByOtherAccount_IsNotSignedIn()
    { Login("parent", "secret1"); Assert.True(Poll(1, "Other").NeedsLogin); }

    [Fact] public void TwoWindowsSessionsAreSeparate()
    { Login("dan", "1111"); Assert.True(Poll(2, "Mom").NeedsLogin); Assert.False(Poll().NeedsLogin); }

    [Fact] public void LeavingWindowsSignsOut()
    { f.Config.SignOutOnAway = false; Login("dan", "1111"); var s = os.S; os.S = []; Run(5, ui: false); os.S = s; Assert.True(Poll().NeedsLogin); }

    [Fact] public void NothingHappensBeforeSetup()
    {
        var o = new FakeOs { S = [new(3, "X", false, false)] }; var g2 = new Guard(new(new(), new()), o, () => { }, () => { });
        for (int i = 0; i < 50; i++) g2.Tick(now.AddSeconds(i * 5), TimeSpan.FromSeconds(5));
        Assert.Empty(o.Gone); Assert.Empty(o.Started); Assert.Empty(o.Net);
        var st = g2.Handle(new() { Cmd = "status" }, 3, "X", false, now).Status!; Assert.True(st.NeedsSetup); Assert.False(st.NeedsLogin);
        Assert.False(g2.Handle(new() { Cmd = "setup", NewPassword = "secret1" }, 3, "X", false, now).Ok);
        Assert.NotNull(g2.Handle(new() { Cmd = "setup", NewPassword = "secret1" }, 4, "Mom", true, now).Text);
        Assert.False(g2.Handle(new() { Cmd = "status" }, 4, "Mom", true, now).Status!.NeedsLogin);
    }

    [Fact] public void KillsBlockedAndRenamed_NeverCritical_OnlyForThatChild()
    {
        dan.Apps = [new() { Exe = "game.exe" }, new() { Exe = "explorer.exe" }];
        os.P = [new(10, "game.exe", null, false), new(11, "homework.exe", "GAME.EXE", false), new(12, "explorer.exe", null, true), new(13, "word.exe", null, false)];
        Login("noa", "2222"); Run(5); Assert.Empty(os.Killed);
        Login("dan", "1111"); Run(5); Assert.Equal([10, 11], os.Killed);
        os.Killed.Clear(); Login("parent", "secret1"); Run(5); Assert.Empty(os.Killed);
    }

    [Fact] public void HomeworkKeepsWindowsParts()
    {
        dan.HomeworkMode = true; dan.HomeworkApps = ["word.exe"]; Login("dan", "1111");
        os.P = [new(1, "word.exe", null, false), new(2, "taskhostw.exe", null, true), new(3, "chrome.exe", null, false)];
        Run(5); Assert.Equal([3], os.Killed);
    }

    [Fact] public void ChildChoosesHomework()
    {
        Assert.False(Send(new() { Cmd = "login", UserId = "dan", Password = "1111", On = true }).Ok); Assert.All(Poll().LoginUsers, u => Assert.False(u.Homework));
        dan.HomeworkApps = ["word.exe"]; dan.HomeworkCounts = false; dan.HomeworkNoInternet = true; dan.DailyMinutes[0] = 1;
        os.P = [new(1, "word.exe", null, false), new(2, "game.exe", null, false)];
        Assert.True(Poll().LoginUsers[0].Homework); Login("dan", "1111"); Assert.True(Poll() is { HomeworkOffer: true, Homework: null }); Run(70); Assert.Empty(os.Killed); Assert.True(Poll().NeedsLogin);
        Assert.True(Login("dan", "1111").Denied); Assert.False(Send(new() { Cmd = "login", UserId = "dan", Password = "bad", On = true }).Ok);
        Assert.True(Send(new() { Cmd = "login", UserId = "dan", Password = "1111", On = true }).Ok); Assert.True(os.Net["Family"]);
        var used = f.UsedToday(dan, now); Run(120); Assert.False(Poll().NeedsLogin); Assert.Contains(2, os.Killed); Assert.DoesNotContain(1, os.Killed); Assert.Equal(used, f.UsedToday(dan, now));
        Assert.Contains("לא נספר", Poll().Homework); Assert.False(dan.HomeworkMode);                    // רק הכניסה הזאת, לא ההגדרה
        Assert.False(Send(new() { Cmd = "homework", On = false }).Ok); Assert.True(Poll().HomeworkChosen);     // אין זמן רגיל לחזור אליו
        dan.DailyMinutes.Clear(); Assert.True(Send(new() { Cmd = "homework", On = false }).Ok); Assert.False(os.Net["Family"]); Assert.False(Poll().HomeworkChosen);
        Assert.True(Send(new() { Cmd = "homework", On = true }).Ok); Send(new() { Cmd = "logout" }); Login("dan", "1111"); Assert.False(Poll().HomeworkChosen);
    }

    [Theory, InlineData("view"), InlineData("grant"), InlineData("pause"), InlineData("lock"), InlineData("nonet"), InlineData("saveuser"),
     InlineData("removeuser"), InlineData("familyaccount"), InlineData("away"), InlineData("city"), InlineData("warn"), InlineData("parentpassword"), InlineData("deny")]
    public void EveryParentCommandNeedsPassword(string cmd)
    {
        Login("dan", "1111");
        var r = Send(new() { Cmd = cmd, UserId = "dan", Minutes = 5, NewPassword = "hacked1", Value = "x", Password = "1111" });
        Assert.False(r.Ok); Assert.Null(r.Parent); Assert.Empty(os.Created); Assert.True(f.Config.SignOutOnAway);
        f.RequireParent("secret1", "mom", now);
    }

    [Fact] public void ViewAndStatusDoNotLeakHashes()
    {
        var v = Send(new() { Cmd = "view", Password = "secret1" });
        foreach (var h in f.Config.UserHashes.Values.Append(f.Config.ParentHash!)) Assert.DoesNotContain(h, Json.To(v) + Json.To(Poll()));
        Assert.Equal(2, v.Parent!.WithPassword.Count);
    }

    [Fact] public void PasswordRulesForUsers()
    {
        Assert.Throws<UserError>(() => f.SaveUser(new() { DisplayName = "חדש" }, null, now));
        Assert.Throws<UserError>(() => f.SaveUser(new() { DisplayName = "חדש" }, "12", now));
        f.SaveUser(Json.From<UserPolicy>(Json.To(dan)), null, now); Assert.True(Login("dan", "1111").Ok);   // שמירה בלי סיסמה לא מוחקת אותה
        f.SaveUser(Json.From<UserPolicy>(Json.To(dan)), "9999", now); Assert.False(Login("dan", "1111").Ok); Assert.True(Login("dan", "9999").Ok);
        for (int i = 0; i < 5; i++) Login("noa", "x"); Assert.Contains("ניסיונות", Login("noa", "2222").Error);
        Assert.True(Login("dan", "9999").Ok);
        Send(new() { Cmd = "removeuser", Password = "secret1", UserId = "dan" }); Assert.True(Poll().NeedsLogin);
    }

    [Fact] public void HoursTextRoundTrip()
    {
        Assert.Equal("15:00-18:00, 19:30-24:00", HoursText.Format(HoursText.Parse("15-18:00,19:30-24")));
        foreach (var bad in new[] { "abc", "18-15", "25-26", "10:75-11" }) Assert.Throws<UserError>(() => HoursText.Parse(bad));
    }

    [Fact] public void TimeUpLimit_KeepsChildSignedInAndExplains()
    {
        dan.DailyMinutes[0] = 1; dan.TimeUp = TimeUp.Limit; dan.TimeUpApps = TimeUpApps.Except; dan.TimeUpList = ["game.exe", "notepad.exe"];
        os.P = [new(1, "game.exe", null, false), new(2, "other.exe", "Game.exe", false), new(3, "notepad.exe", null, true), new(4, "word.exe", null, false)];
        Login("dan", "1111"); var n = new List<string>(); Run(50, notices: n); Assert.Empty(os.Killed); Assert.False(os.Net["Family"]);
        Run(60, notices: n);
        Assert.False(Poll().NeedsLogin); Assert.Contains("game", Poll().Limited); Assert.True(os.Net["Family"]);
        Assert.Equal([1, 2, 3], os.Killed.Distinct().Order());        // גם בשם אחר, וגם תוכנה של Windows שנרשמה במפורש
        Assert.Single(n, x => x.StartsWith("הזמן נגמר")); Assert.DoesNotContain(n, x => x.Contains("0 דקות"));
        Send(new() { Cmd = "logout" }); Assert.True(Login("dan", "1111").Ok);
        Send(new() { Cmd = "request", Minutes = 30 }); Assert.Equal(30, f.State.Requests[0].Minutes);
        Send(new() { Cmd = "grant", UserId = "dan", Minutes = 15, Password = "secret1" }); Run(10); Assert.Null(Poll().Limited); Assert.False(os.Net["Family"]);
    }

    // ---------- אתרים ----------

    [Fact] public void Images_LevelRequestReportAndAlarm()
    {
        Login("dan", "1111"); Assert.Equal(ImageLevel.Off, Poll().Images); Run(90); Assert.Null(g.ImageProblem);          // מי שהיה לו חשבון קודם: כבוי
        dan.WithSites(); Assert.True(Poll() is { Images: ImageLevel.Modest, HidesImages: true });
        void Beat(int n, string? bad = null) => Assert.True(Send(new() { Cmd = "images", Minutes = n, Text = bad }).Ok);
        Beat(3); Run(50); Beat(2); Run(50); Assert.Null(g.ImageProblem); Assert.Equal(5, f.State.Usage["dan"].Values.Single().Images);
        Run(30); Assert.NotNull(g.ImageProblem); Assert.Contains(f.State.Audit, a => a.Text.Contains("הסתרת התמונות לא פועלת")); Beat(0); Run(5); Assert.Null(g.ImageProblem);
        Beat(0, "אין מודל"); Run(5); Assert.Equal("אין מודל", g.ImageProblem); Beat(-5); Run(5); Assert.Null(g.ImageProblem); Assert.Equal(5, f.State.Usage["dan"].Values.Single().Images);
        // בקשה עם קישור, ואישור לזמן
        Assert.True(Send(new() { Cmd = "request", Kind = GrantKind.Images, Value = "https://example.com/a?b=1", Text = "בחלון: חוף" }).Ok); Assert.Equal(("", "https://example.com/a?b=1"), (f.State.Requests.Single().Value, f.State.Requests.Single().Link));
        Send(new() { Cmd = "request", Kind = GrantKind.Images, Value = "bla" }); Assert.Equal("", f.State.Requests.Single().Link);
        Send(new() { Cmd = "grant", Password = "secret1", UserId = "dan", Kind = GrantKind.Images, Minutes = 1 }); Assert.Empty(f.State.Requests); Assert.True(Poll() is { Images: ImageLevel.Off, HidesImages: true }); Beat(9); Assert.Equal(5, f.State.Usage["dan"].Values.Single().Images);
        Run(70); Assert.Equal(ImageLevel.Modest, Poll().Images); Beat(0);
        Send(new() { Cmd = "logout" }); Assert.Equal(ImageLevel.Off, Poll().Images); Beat(4); Run(90); Assert.Null(g.ImageProblem); Login("parent", "secret1"); Assert.Equal(ImageLevel.Off, Poll().Images);
    }

    [Fact] public void Sites_RulesFollowWhoIsSignedIn()
    {
        dan.WithSites(); os.Network = new("n1", "הבית", ""); Run(5); Assert.Null(os.Sites.GetValueOrDefault("Family"));
        Login("dan", "1111"); Assert.NotNull(os.Sites["Family"]!.Block("pornhub.com", null)); Assert.False(os.Net["Family"]);
        // רשת מסומנת: הספק מטפל בזה. סימון "אין סינון" גובר על הזיהוי
        Response Mark(string? provider, bool too = false) => Send(new() { Cmd = "network", Password = "secret1", UserId = "n1", Text = "הבית", Value = provider, On = too });
        Assert.True(Mark("netfree").Ok); Run(5); Assert.Null(os.Sites["Family"]!.Block("pornhub.com", null)); Mark("rimon", true); Run(5); Assert.NotNull(os.Sites["Family"]!.Block("pornhub.com", null));
        os.Network = os.Network with { Detected = "netfree" }; Mark(""); Run(5); Assert.NotNull(os.Sites["Family"]!.Block("pornhub.com", null)); Mark(null); Run(5); Assert.Null(os.Sites["Family"]!.Block("pornhub.com", null)); Assert.False(Mark("zzz").Ok);
        os.Network = new("cafe", "בית קפה", ""); Run(5); Assert.NotNull(os.Sites["Family"]!.Block("pornhub.com", null));
        Send(new() { Cmd = "logout" }); Run(5); Assert.Null(os.Sites["Family"]); Login("parent", "secret1"); Run(5); Assert.Null(os.Sites["Family"]);
    }

    [Fact] public void Sites_RequestOneSite_ApproveForTimeOrForever()
    {
        dan.WithSites(); dan.BlockedTopics.Add("games"); Login("dan", "1111"); Run(5);
        os.Hits = [new("dan", "roblox.com", "משחקים"), new("dan", "ynet.co.il", null)]; Run(5);
        Assert.Equal("roblox.com", Poll().BlockedSites.Single().Site); var day = f.State.Usage["dan"].Values.Single(); Assert.Equal("משחקים", day.Blocked["roblox.com"]); Assert.Equal(1, day.Sites["ynet.co.il"]);
        Assert.False(Send(new() { Cmd = "request", Kind = GrantKind.Site, Value = "bla" }).Ok);
        Assert.True(Send(new() { Cmd = "request", Kind = GrantKind.Site, Value = "https://www.roblox.com/games/5?x=1" }).Ok); var q = f.State.Requests.Single(); Assert.Equal(("roblox.com", "https://www.roblox.com/games/5?x=1"), (q.Value, q.Link));
        Send(new() { Cmd = "request", Kind = GrantKind.Site, Value = "javascript://roblox.com/%0aalert(1)" }); Assert.Equal("", f.State.Requests.Single().Link);
        Send(new() { Cmd = "grant", Password = "secret1", UserId = "dan", Kind = GrantKind.Site, Value = "roblox.com", Minutes = 1 }); Assert.Empty(f.State.Requests); Run(5);
        Assert.Null(os.Sites["Family"]!.Block("roblox.com", null)); Assert.NotNull(os.Sites["Family"]!.Block("poki.com", null)); Run(70); Assert.NotNull(os.Sites["Family"]!.Block("roblox.com", null));
        Send(new() { Cmd = "allowsite", Password = "secret1", UserId = "dan", Value = "roblox.com" }); Run(5); Assert.Null(os.Sites["Family"]!.Block("roblox.com", null));
        Send(new() { Cmd = "blocksite", Password = "secret1", UserId = "dan", Value = "roblox.com" }); Run(5); Assert.NotNull(os.Sites["Family"]!.Block("roblox.com", null)); Assert.Empty(dan.AllowedSites);
    }

    [Fact] public void Sites_ApprovedSiteOpensAloneWhenInternetIsBlocked()
    {
        Login("noa", "2222"); Run(5); Assert.True(os.Net["Family"]);
        Send(new() { Cmd = "grant", Password = "secret1", UserId = "noa", Kind = GrantKind.Site, Value = "wikipedia.org", Minutes = 1 }); Run(5);
        Assert.False(os.Net["Family"]); Assert.Null(os.Sites["Family"]!.Block("he.wikipedia.org", null)); Assert.NotNull(os.Sites["Family"]!.Block("ynet.co.il", null)); Assert.True(Poll().SitesOnly);
        os.SiteProblem = "x"; Run(5); Assert.True(os.Net["Family"]); os.SiteProblem = null; Run(5); Assert.False(os.Net["Family"]);
        Send(new() { Cmd = "nonet", Password = "secret1", UserId = "noa", Minutes = 5 }); Run(5); Assert.True(os.Net["Family"]); Send(new() { Cmd = "nonet", Password = "secret1", UserId = "noa" }); Run(5); Assert.False(os.Net["Family"]);
        Run(70); Assert.True(os.Net["Family"]); Assert.Null(os.Sites["Family"]);
    }

    [Fact] public void Sites_FilterThatCannotStart()
    {
        os.SitesFail = true; dan.WithSites(); Login("dan", "1111"); Run(5); Assert.False(os.Net["Family"]);
        (dan.Sites, dan.AllowedSites) = (SiteMode.Only, ["wikipedia.org"]); Run(35); Assert.True(os.Net["Family"]);      // רשימה לבנה בלי סינון: סגור
        os.SitesFail = false; Run(40); Assert.False(os.Net["Family"]); Assert.NotNull(os.Sites["Family"]);
        dan.AllowedSites = []; Assert.False(Send(new() { Cmd = "saveuser", Password = "secret1", User = Json.From<UserPolicy>(Json.To(dan)) }).Ok);
    }

    int Alerts(string text) => f.Alerts(now).Count(a => a.Text.Contains(text));

    [Fact] public void Alert_NewProgramOnlyAfterFirstDays()
    {
        static Proc P(string exe) => new(9, exe, null, false, exe);
        os.P = [P("old.exe")];
        for (int i = 0; i < 3; i++) { Login("dan", "1111"); Run(10); now = now.AddDays(1); }        // ימים ראשונים: הכול חדש, ושקט
        Assert.Empty(f.Alerts(now)); Login("dan", "1111"); Run(10); Assert.Empty(f.Alerts(now));
        os.P = [P("old.exe"), P("fresh.exe"), P("FreshUpdater.exe"), new(8, "sys.exe", null, true)]; Run(20);
        Assert.Equal("תוכנה חדשה: fresh", Assert.Single(f.Alerts(now)).Text.Replace(".exe", ""));
        now = now.AddDays(1); Login("dan", "1111"); Run(10); Assert.Single(f.Alerts(now));          // למחרת היא כבר מוכרת
        f.State.AddOther("dan", f.DayOf(now), new() { Apps = { ["there.exe"] = 1 } }); os.P = [P("there.exe")]; Run(10); Assert.Single(f.Alerts(now));   // מוכרת ממחשב אחר
        now = now.AddDays(8); Assert.Empty(f.Alerts(now));
    }

    [Fact] public void Alert_PasswordTriesClockAndSeen()
    {
        for (int i = 0; i < 2; i++) { Login(Guard.ParentId, "bad"); now = now.AddMinutes(5); }
        Assert.Empty(f.Alerts(now)); Login("dan", "bad"); Login("dan", "bad"); Assert.Empty(f.Alerts(now));
        Login(Guard.ParentId, "bad"); now = now.AddMinutes(5); Login(Guard.ParentId, "bad"); Assert.Equal(1, Alerts("סיסמת הורים שגויה"));
        Run(5); now = now.AddHours(-1); Run(5); Assert.Equal(1, Alerts("הוזז"));
        now = now.AddHours(2); Assert.True(Send(new() { Cmd = "alertsseen", Password = "secret1" }).Ok); Assert.Equal(now, f.State.AlertsSeen); Assert.False(Send(new() { Cmd = "alertsseen", Password = "no" }).Ok);
    }

    [Fact] public void Alert_BlockedProgramTriedAgain()
    {
        dan.Apps = [new() { Exe = "game.exe" }]; Login("dan", "1111"); os.P = [new(5, "game.exe", null, false, "Game")];
        Run(100); Assert.Equal(0, Alerts("ניסיונות חוזרים")); Run(200); Assert.Equal(1, Alerts("ניסיונות חוזרים"));
    }

    [Fact] public void Rewards_DoneApproveSaveUse()
    {
        dan.Tasks = [new() { Id = "room", Name = "סידור החדר", Minutes = 20 }, new() { Id = "one", Name = "חד פעמי", Minutes = 10, Once = true }];
        for (int d = 0; d < 7; d++) dan.DailyMinutes[d] = 30; dan.WeeklyMinutes = 30;
        Login("dan", "1111"); string St(string id) => Poll().Tasks.First(t => t.Id == id).State;
        Assert.True(Send(new() { Cmd = "request", Kind = GrantKind.Time }).Ok);
        Assert.True(Send(new() { Cmd = "taskdone", Value = "room" }).Ok); Assert.False(Send(new() { Cmd = "taskdone", Value = "room" }).Ok); Assert.False(Send(new() { Cmd = "taskdone", Value = "x" }).Ok); Send(new() { Cmd = "taskdone", Value = "one" });
        Assert.Equal(("pending", 3), (St("room"), f.State.Requests.Count));
        Send(new() { Cmd = "request", Kind = GrantKind.Time }); Assert.Equal(3, f.State.Requests.Count);       // בקשת זמן לא מוחקת משימות שממתינות
        f.Grant("dan", GrantKind.Time, "", 1, now); Assert.Equal(2, f.State.Requests.Count); f.State.Grants.Clear();
        var q = f.State.Requests.First(r => r.Task == "room").Id; Assert.False(Send(new() { Cmd = "reward", Value = q, Password = "1111" }).Ok); Assert.True(Send(new() { Cmd = "reward", Value = q, Password = "secret1" }).Ok);
        Assert.False(Send(new() { Cmd = "reward", Value = q, Password = "secret1" }).Ok); var st = Poll(); Assert.Contains(st.Notices, n => n.Contains("כל הכבוד")); Assert.Equal("done", st.Tasks[0].State); Assert.Equal(20, Assert.Single(st.Rewards).Minutes); Assert.Equal(30, st.MinutesLeft);
        Send(new() { Cmd = "reward", Value = f.State.Requests.First(r => r.Task == "one").Id, Password = "secret1" }); Assert.Single(f.ById("dan").Tasks);         // חד-פעמית נמחקה

        // נגמר הזמן: משתמשים בפרס ממסך הכניסה, רק עם הסיסמה
        Run(31 * 60); Assert.True(Poll().NeedsLogin); var no = Login("dan", "1111"); Assert.True(no.Denied); Assert.Equal(2, no.Rewards.Count); var id = no.Rewards.First(r => r.Minutes == 20).Id;
        Assert.False(Send(new() { Cmd = "usereward", UserId = "dan", Password = "bad", Value = id }).Ok); Assert.False(Send(new() { Cmd = "usereward", UserId = "noa", Password = "2222", Value = id }).Ok);
        Assert.True(Send(new() { Cmd = "usereward", UserId = "dan", Password = "1111", Value = id }).Ok); Assert.True(Login("dan", "1111").Ok); Assert.InRange(Poll().MinutesLeft!.Value, 19, 20);
        Assert.False(Send(new() { Cmd = "usereward", Value = id }).Ok);
        now = now.AddDays(1); Login("dan", "1111"); Assert.Equal("", f.TaskState(dan, dan.Tasks[0], now)); Assert.InRange(f.Evaluate(dan, now).MinutesLeft ?? -1, 0, 20);     // הפרס היומי לא עובר למחר
        Send(new() { Cmd = "unreward", Value = f.Unused(dan).Single().Id, Password = "secret1" }); Assert.Empty(f.Unused(dan));
        now = now.AddDays(10); f.Prune(now); Assert.Empty(f.State.Rewards);
    }

    [Fact] public void Rewards_DoNotOpenClosedHoursAndAreKept()
    {
        f.State.Rewards.Add(new() { Id = "r", UserId = "dan", Text = "x", Minutes = 20, Day = f.DayOf(now) }); Login("dan", "1111");
        Assert.Contains("לשמור", Send(new() { Cmd = "usereward", Value = "r" }).Error);       // אין מכסה: אין במה להשתמש
        for (int d = 0; d < 7; d++) { dan.DailyMinutes[d] = 30; dan.Hours[d] = []; } Run(5);
        Assert.Contains("נשמר", Send(new() { Cmd = "usereward", UserId = "dan", Password = "1111", Value = "r" }).Error); Assert.Single(f.Unused(dan));
        f.SetOverride(f.State.Locks, "*", 60, "נעילה", now); dan.Hours.Clear(); Assert.False(Send(new() { Cmd = "usereward", UserId = "dan", Password = "1111", Value = "r" }).Ok); Assert.Single(f.Unused(dan));
        f.ChangeId(dan, "d2"); Assert.Single(f.Unused(dan)); Assert.Throws<UserError>(() => { dan.Tasks = [new() { Name = "a", Minutes = 0 }]; f.SaveUser(dan, null, now); });
        f.Forget(dan); Assert.Empty(f.State.Rewards);
    }
}
