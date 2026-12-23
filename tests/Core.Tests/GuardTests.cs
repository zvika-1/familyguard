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
}
