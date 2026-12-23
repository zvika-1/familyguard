using FamilyGuard.Core;

public class CoreTests
{
    static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    static DateTimeOffset At(int day, int h, int m = 0) => new(2026, 12, day, h, m, 0, TimeSpan.Zero); // 20.12.2026 = יום ראשון
    static Family New(params UserPolicy[] users) => new(new() { TimeZoneId = "UTC", Users = users.ToList() }, new());
    static UserPolicy Kid(Action<UserPolicy>? f = null)
    { var u = new UserPolicy { Id = "dan", DisplayName = "דן" }; f?.Invoke(u); return u; }

    [Fact] public void Hours_InsideOutsideAndMissingDay()
    {
        var u = Kid(k => { k.Hours[0] = [new(900, 1080)]; k.Hours[1] = []; });
        var f = New(u);
        Assert.Equal(60, f.Evaluate(u, At(20, 17)).MinutesLeft);
        Assert.False(f.Evaluate(u, At(20, 18)).Allowed);
        Assert.False(f.Evaluate(u, At(21, 12)).Allowed);      // רשימה ריקה = אסור כל היום
        Assert.True(f.Evaluate(u, At(22, 12)).Allowed);       // יום בלי הגדרה = מותר
    }

    [Fact] public void Hours_ContinueAcrossMidnightAndAdjacentRanges()
    {
        var u = Kid(k => { k.Hours[0] = [new(1200, 1320), new(1320, 1440)]; k.Hours[1] = [new(0, 60)]; });
        Assert.Equal(180, New(u).Evaluate(u, At(20, 22)).MinutesLeft);
    }

    [Fact] public void DailyAndWeeklyQuota()
    {
        var u = Kid(k => { k.DailyMinutes[0] = 60; k.DailyMinutes[1] = 60; k.WeeklyMinutes = 90; });
        var f = New(u);
        f.AddUsage(u, 60, [], At(20, 10));
        Assert.Equal("הזמן היומי נגמר", f.Evaluate(u, At(20, 11)).Reason);
        Assert.Equal(30, f.Evaluate(u, At(21, 11)).MinutesLeft);
        f.AddUsage(u, 30, [], At(21, 11));
        Assert.Equal("הזמן השבועי נגמר", f.Evaluate(u, At(22, 11)).Reason);
        Assert.True(f.Evaluate(u, At(27, 11)).Allowed);       // שבוע חדש ביום ראשון
    }

    [Fact] public void TimeGrant_ExtendsThenExpires()
    {
        var u = Kid(k => k.DailyMinutes[0] = 0);
        var f = New(u);
        f.AddRequest(u, GrantKind.Time, "", "סיום עבודה", At(20, 10));
        f.Grant("dan", GrantKind.Time, "", 30, At(20, 10));
        Assert.Empty(f.State.Requests);
        Assert.Equal(20, f.Evaluate(u, At(20, 10, 10)).MinutesLeft);
        Assert.False(f.Evaluate(u, At(20, 10, 30)).Allowed);
    }

    [Fact] public void Pause_OpensEverything_ButLockWins()
    {
        var u = Kid(k => { k.DailyMinutes[0] = 0; k.InternetEnabled = false; k.Apps.Add(new() { Exe = "game" }); });
        var f = New(u); var t = At(20, 10);
        f.SetOverride(f.State.Pauses, "*", 60, "השהיה", t);
        Assert.True(f.Evaluate(u, t) is { Allowed: true, Internet: true, Paused: true });
        Assert.Null(f.AppBlockReason(u, "game.exe", t));
        f.AddUsage(u, 5, ["game.exe"], t);
        Assert.Equal(0, f.UsedToday(u, t));
        f.SetOverride(f.State.Locks, "dan", 10, "נעילה", t);
        Assert.False(f.Evaluate(u, t).Allowed);
        f.SetOverride(f.State.Locks, "dan", 0, "נעילה", t);
        Assert.True(f.Evaluate(u, t).Allowed);
    }

    [Fact] public void Internet_OffGrantAndFamilyCut()
    {
        var u = Kid(k => k.InternetEnabled = false); var f = New(u); var t = At(20, 10);
        Assert.False(f.Evaluate(u, t).Internet);
        f.Grant("dan", GrantKind.Internet, "", 15, t);
        Assert.True(f.Evaluate(u, t).Internet);
        f.SetOverride(f.State.NoInternet, "*", 60, "ניתוק", t);
        Assert.False(f.Evaluate(u, t).Internet);
    }

    [Fact] public void Apps_BlockLimitGrantHomework()
    {
        var u = Kid(k => { k.Apps.Add(new() { Exe = "Bad.EXE" }); k.Apps.Add(new() { Exe = "game", DailyMinutes = 30 }); });
        var f = New(u); var t = At(20, 10);
        Assert.NotNull(f.AppBlockReason(u, "bad.exe", t));
        Assert.Null(f.AppBlockReason(u, "GAME.exe", t));
        f.AddUsage(u, 30, ["Game.exe"], t);
        Assert.NotNull(f.AppBlockReason(u, "game.exe", t));
        f.Grant("dan", GrantKind.App, "game.exe", 10, t);
        Assert.Null(f.AppBlockReason(u, "game.exe", t));
        u.HomeworkMode = true; u.HomeworkApps.Add("winword");
        Assert.Null(f.AppBlockReason(u, "WINWORD.EXE", t));
        Assert.NotNull(f.AppBlockReason(u, "chrome.exe", t));
    }

    [Fact] public void ParentIsNeverLimited()
    {
        var u = Kid(k => { k.Role = Role.Parent; k.DailyMinutes[0] = 0; }); var f = New(u);
        f.SetOverride(f.State.Locks, "*", 60, "נעילה", At(20, 10));
        Assert.True(f.Evaluate(u, At(20, 10)).Allowed);
    }

    [Fact] public void PasswordThrottleAndRecovery()
    {
        var f = New(); var t = At(20, 10);
        var code = f.SetUp("secret1", t);
        Assert.Throws<UserError>(() => f.SetUp("another1", t));
        f.RequireParent("secret1", "dan", t);
        for (int i = 0; i < 5; i++) Assert.Throws<UserError>(() => f.RequireParent("x", "dan", t));
        Assert.Contains("ניסיונות", Assert.Throws<UserError>(() => f.RequireParent("secret1", "dan", t)).Message);
        f.RequireParent("secret1", "mom", t);                 // ילד לא יכול לחסום את ההורה
        f.RequireParent("secret1", "dan", t.AddSeconds(31));
        var next = f.Recover(code.ToLower().Replace("-", " "), "newpass", "mom", t);
        f.RequireParent("newpass", "mom", t);
        Assert.Throws<UserError>(() => f.Recover(code, "hacked1", "mom", t));
        Assert.NotEqual(code, next);
    }

    [Fact] public void Prune_KeepsSixtyDays()
    {
        var u = Kid(); var f = New(u); var now = At(20, 10);
        f.AddUsage(u, 5, [], now.AddDays(-61)); f.AddUsage(u, 5, [], now.AddDays(-59));
        f.Prune(now);
        Assert.Single(f.State.Usage["dan"]);
    }

    [Fact] public void Clock_BackwardsIsLogged()
    {
        var f = New(); f.GuardClock(At(20, 10)); f.GuardClock(At(20, 9));
        Assert.Contains(f.State.Audit, a => a.Text.Contains("הוזז"));
    }

    [Fact] public void Store_RoundTripAndBackup()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "c.json");
        var s = new JsonStore<FamilyConfig>(path);
        var c = new FamilyConfig { Users = [Kid(k => k.Hours[0] = [new(1, 2)])] };
        s.Save(c); c.RetentionDays = 7; s.Save(c);
        Assert.Equal(new TimeRange(1, 2), s.Load().Users[0].Hours[0][0]);
        File.WriteAllText(path, "{garbage");
        Assert.Equal(60, s.Load().RetentionDays);
        File.WriteAllText(path + ".bak", "x");
        Assert.Throws<InvalidDataException>(() => s.Load());  // לא מתחילים מחדש בשקט, אחרת הילד "מאפס" את ההגנה
    }

    [Fact] public void Duplicates_And_BadRanges_Rejected()
    {
        var f = New(Kid());
        Assert.Throws<UserError>(() => f.SaveUser(new() { DisplayName = "דן" }, "1234", At(20, 1)));
        Assert.Throws<UserError>(() => f.SaveUser(Kid(k => k.Hours[0] = [new(100, 50)]), null, At(20, 1)));
    }

    [Theory]
    [InlineData("2026-09-11", 5)] [InlineData("2026-09-12", 6)] [InlineData("2026-09-13", 6)]   // ערב ראש השנה, א, ב תשפ"ז
    [InlineData("2026-09-20", 5)] [InlineData("2026-09-21", 6)]                                 // ערב כיפור, כיפור
    [InlineData("2026-09-27", 0)] [InlineData("2026-10-03", 6)]                                 // חול המועד הוא יום רגיל, שמחת תורה
    [InlineData("2027-04-21", 5)] [InlineData("2027-04-22", 6)] [InlineData("2027-04-28", 6)]   // פסח בשנה מעוברת
    [InlineData("2027-06-10", 5)] [InlineData("2027-06-11", 6)] [InlineData("2026-04-02", 6)]   // שבועות, פסח בשנה רגילה
    [InlineData("2026-12-22", 2)]
    public void Holidays_LikeShabbat(string date, int index)
    {
        var d = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(index, HebrewDays.Index(Kid(), d));
        Assert.Equal((int)d.DayOfWeek, HebrewDays.Index(Kid(k => k.HolidaysLikeShabbat = false), d));
    }

    [Theory]
    [InlineData("2026-12-25", "ירושלים", 14 * 60, 15 * 60 + 20)] [InlineData("2027-06-25", "ירושלים", 16 * 60 + 8, 17 * 60 + 31)] [InlineData("2027-03-19", "תל אביב", 15 * 60 + 32, 16 * 60 + 27)]
    public void Shabbat_TimesMatchTheCalendar(string date, string city, int entry, int exit)
    {
        var d = DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture); var c = Shabbat.Find(city);
        Assert.InRange(Shabbat.EntryUtc(d, c), entry - 3, entry + 3); Assert.InRange(Shabbat.ExitUtc(d, c), exit - 4, exit + 4);
    }

    [Fact] public void Shabbat_FridayEndsBefore_SaturdayStartsAfter()
    {
        // 25.12.2026 שישי. השעון בבדיקה הוא UTC
        var c = Shabbat.Cities[0]; int entry = Shabbat.EntryUtc(new(2026, 12, 25), c), exit = Shabbat.ExitUtc(new(2026, 12, 26), c);
        var u = Kid(k => { k.ShabbatBefore = 30; k.ShabbatAfter = 20; }); var f = New(u);
        Assert.Equal(60, f.Evaluate(u, At(25, 0).AddMinutes(entry - 90)).MinutesLeft);
        Assert.Contains("לפני שבת", f.Evaluate(u, At(25, 0).AddMinutes(entry - 30)).Reason);
        Assert.Contains("אחרי צאת שבת", f.Evaluate(u, At(26, 10)).Reason); Assert.False(f.Evaluate(u, At(26, 0).AddMinutes(exit + 19)).Allowed);
        Assert.True(f.Evaluate(u, At(26, 0).AddMinutes(exit + 20)).Allowed); Assert.Null(f.Evaluate(u, At(22, 10)).MinutesLeft);     // באמצע השבוע אין ספירה לאחור
        u.Hours[6] = []; Assert.True(f.Evaluate(u, At(26, 22)).Allowed);                 // שבת סגורה, מוצאי שבת פתוחים
        u.Hours[6] = [new(0, 1200)]; Assert.False(f.Evaluate(u, At(26, 21)).Allowed); Assert.True(f.Evaluate(u, At(26, 19)).Allowed);
        u.Hours[5] = [new(540, 660)]; Assert.False(f.Evaluate(u, At(25, 12)).Allowed);   // השעות הרגילות ממשיכות לחול
        u.ShabbatAfter = null; Assert.True(f.Evaluate(u, At(26, 10)).Allowed);
    }

    [Fact] public void Shabbat_HolidayNextToShabbatIsOneBlock()
    {
        var u = Kid(k => { k.ShabbatBefore = 0; k.ShabbatAfter = 0; }); var f = New(u);
        DateTimeOffset T(string s) => DateTimeOffset.Parse(s + "Z", System.Globalization.CultureInfo.InvariantCulture);
        // ראש השנה תשפ"ז: שבת וראשון. שבועות 2027: שישי, ואחריו שבת
        Assert.False(f.Evaluate(u, T("2026-09-12T20:00")).Allowed); Assert.False(f.Evaluate(u, T("2026-09-13T10:00")).Allowed); Assert.True(f.Evaluate(u, T("2026-09-13T20:00")).Allowed);
        Assert.True(f.Evaluate(u, T("2027-06-10T10:00")).Allowed); Assert.False(f.Evaluate(u, T("2027-06-10T18:00")).Allowed); Assert.False(f.Evaluate(u, T("2027-06-11T20:00")).Allowed); Assert.True(f.Evaluate(u, T("2027-06-12T20:00")).Allowed);
        u.HolidaysLikeShabbat = false; Assert.True(f.Evaluate(u, T("2026-09-13T10:00")).Allowed);
    }

    [Fact] public void Homework_InternetAndCounting()
    {
        var u = Kid(k => { k.HomeworkMode = true; k.HomeworkApps = ["winword.exe"]; k.HomeworkNoInternet = true; k.DailyMinutes[0] = 30; }); var f = New(u); var t = At(20, 10);
        Assert.False(f.Evaluate(u, t).Internet); f.AddUsage(u, 30, [], t); Assert.False(f.Evaluate(u, t).Allowed);
        u.HomeworkCounts = false; Assert.True(f.Evaluate(u, t) is { Allowed: true, MinutesLeft: null });       // לא על חשבון הזמן
        f.AddUsage(u, 15, ["winword.exe"], t); Assert.Equal(30, f.UsedToday(u, t)); Assert.Equal(15, f.State.Usage["dan"]["2026-12-20"].Homework);
        u.Hours[0] = [new(0, 600)]; Assert.False(f.Evaluate(u, t).Allowed);                                     // שעות הפעילות נשארות
        f.Grant("dan", GrantKind.Internet, "", 10, t); Assert.True(f.Evaluate(u, t).Internet);
        u.HomeworkMode = false; u.Hours.Clear(); Assert.False(f.Evaluate(u, t).Allowed);
    }

    [Fact] public void AppNames_HebrewThenInstalledThenSeen()
    {
        var f = New(Kid()); f.SetApps(new() { ["WINWORD.EXE"] = "Word 2016", ["Super.exe"] = "Super Game" }); f.SeeApp("steamy.exe", "Steamy"); f.SeeApp("super.exe", "x"); f.State.OtherApps["far.exe"] = "רחוק";
        Assert.Equal(["וורד (Word)", "Super Game", "Steamy", "רחוק", "zzz"], new[] { "winword", "super.exe", "steamy.exe", "far.exe", "zzz.exe" }.Select(f.AppName));
        Assert.Equal(["steamy.exe", "super.exe", "winword.exe"], AppNames.Mine(f.State).Keys); Assert.Equal(4, AppNames.All(f.State).Count);
    }

    [Fact] public void TimeUp_StaysSignedInWithLimits()
    {
        var u = Kid(k => { k.DailyMinutes[0] = 30; k.TimeUp = TimeUp.Limit; k.TimeUpApps = TimeUpApps.Only; k.TimeUpList = ["winword.exe"]; });
        var f = New(u); f.AddUsage(u, 29, [], At(20, 10));
        Assert.Null(f.AppBlockReason(u, "game.exe", At(20, 10))); Assert.True(f.Evaluate(u, At(20, 10)).Internet);
        f.AddUsage(u, 1, [], At(20, 10));
        var d = f.Evaluate(u, At(20, 10)); Assert.True(d is { Allowed: true, Limited: true, Internet: false, MinutesLeft: 0 });
        Assert.NotNull(f.AppBlockReason(u, "game.exe", At(20, 10))); Assert.Null(f.AppBlockReason(u, "WinWord", At(20, 10)));
        f.AddUsage(u, 20, ["winword.exe"], At(20, 10)); Assert.Equal(30, f.UsedToday(u, At(20, 10)));      // אחרי הסוף לא נספר
        u.TimeUpApps = TimeUpApps.Except; Assert.Null(f.AppBlockReason(u, "game.exe", At(20, 10))); Assert.NotNull(f.AppBlockReason(u, "winword.exe", At(20, 10)));
        f.Grant("dan", GrantKind.App, "winword.exe", 10, At(20, 10)); Assert.Null(f.AppBlockReason(u, "winword.exe", At(20, 10)));
        f.Grant("dan", GrantKind.Internet, "", 10, At(20, 10)); Assert.True(f.Evaluate(u, At(20, 10)).Internet);
        f.Grant("dan", GrantKind.Time, "", 15, At(20, 10)); Assert.True(f.Evaluate(u, At(20, 10)) is { Limited: false, MinutesLeft: 15 });
        f.SetOverride(f.State.Locks, "dan", 10, "נעילה", At(20, 10)); Assert.False(f.Evaluate(u, At(20, 10)).Allowed);    // נעילה של ההורים מלאה תמיד
        u.TimeUp = TimeUp.Lock; f.State.Locks.Clear(); Assert.False(f.Evaluate(u, At(20, 11)).Allowed);
    }
}
