// כל בדיקה במחלקה משלה, כדי שירוצו במקביל.
// רץ מול סביבת הדמה של Firebase, עם חוקי האבטחה האמיתיים:
//   cd cloud && npx firebase emulators:exec --project demo-fg "dotnet test ../tests/Cloud.Tests"
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using FamilyGuard.Core;

public abstract class CloudBase : IAsyncLifetime
{
    protected const string Ns = "demo-fg-default-rtdb", Db = "http://127.0.0.1:9000", Auth = "http://127.0.0.1:9099";
    protected static readonly HttpClient Http = new();
    protected readonly CancellationTokenSource _stop = new();
    readonly List<Pc> _pcs = [];
    protected Parent mom = null!;

    /// <summary>הורה בטלפון: כניסה עם Google (מדומה) וקריאות ישירות.</summary>
    protected class Parent
    {
        public string Uid = "", Token = "";
        public static async Task<Parent> SignIn(string who)
        {
            var body = new { postBody = "providerId=google.com&id_token=" + Uri.EscapeDataString($$"""{"sub":"{{who}}","email":"{{who}}@example.com","email_verified":true}"""), requestUri = "http://localhost", returnSecureToken = true };
            var j = await (await Http.PostAsJsonAsync($"{Auth}/identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key=x", body)).Content.ReadFromJsonAsync<JsonNode>();
            return new() { Uid = (string)j!["localId"]!, Token = (string)j["idToken"]! };
        }
        public async Task<bool> Write(string path, object? v, string method = "PUT")
        {
            var r = await Http.SendAsync(new(new(method), $"{Db}/{path}.json?ns={Ns}&auth={Token}") { Content = new StringContent(v is JsonNode n ? n.ToJsonString() : Json.To(v), Encoding.UTF8, "application/json") });
            return r.IsSuccessStatusCode;
        }
        public async Task<JsonNode?> Read(string path)
        {
            var r = await Http.GetAsync($"{Db}/{path}.json?ns={Ns}&auth={Token}");
            if (!r.IsSuccessStatusCode) throw new UnauthorizedAccessException();
            return JsonNode.Parse(await r.Content.ReadAsStringAsync());
        }
        public Task<bool> Create(string fid) => Write("families/" + fid, new { name = "כהן", parents = new Dictionary<string, object> { [Uid] = new { email = "a@b" } } });
        public async Task<string> Code(string fid, string kind, int minutes = 10)
        {
            var c = Passwords.NewRecoveryCode().Replace("-", "")[..8];
            Assert.True(await Write("joinCodes/" + c, new { fid, kind, exp = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds() })); return c;
        }
    }

    protected class Pc : IPlatform
    {
        public Family F = new(new() { TimeZoneId = "UTC" }, new()); public Guard G; public CloudSync C; public CloudLink L = new(); public List<string> Log = [];
        public Pc(CancellationToken stop, bool offline = false)
        {
            F.SetUp("secret1", DateTimeOffset.UtcNow);
            G = new(F, this, () => { }, () => { }, Log.Add);
            C = G.Cloud = new(G, new() { ApiKey = "x", DatabaseURL = Db, AuthEmulator = Auth, Namespace = Ns }, L, _ => { }, Log.Add);
            _ = Task.Run(() => C.Run(stop));
        }
        public Task<Response> Send(Request r) => G.HandleAsync(r, 1, "Family", false, DateTimeOffset.UtcNow, default);
        public async Task Link(string code, string name) { var r = await Send(new() { Cmd = "cloudlink", Password = "secret1", Value = code, Text = name }); Assert.True(r.Ok, r.Error + string.Join("\n", Log)); }
        public UserPolicy Add(string id, string name) { var u = new UserPolicy { Id = id, DisplayName = name }; G.Sync(f => f.SaveUser(u, "1111", DateTimeOffset.UtcNow)); return u; }
        public UserPolicy? User(string id) => G.Sync(f => f.Config.Users.FirstOrDefault(u => u.Id == id));
        public IReadOnlyList<Session> ActiveSessions() => [new(1, "Family", false, false)];
        public IReadOnlyList<Proc> Processes(int s) => [];
        public void Kill(int p) { } public void Disconnect(int s) { } public void ShowMessage(int s, string t) { } public void SetInternetBlocked(string u, bool b) { }
        public void SetTaskManagerBlocked(string u, bool b) { } public void SetSites(string u, SiteRules? r) { } public string? SiteProblem => null; public IReadOnlyList<SiteHit> TakeSites() => []; public NetworkInfo? Network => new("n1", "הבית", "netfree");
        public void StartUi(int s) { } public void CreateFamilyAccount(string n) { }
    }

    public async Task InitializeAsync() { Passwords.Iterations = 1000; CloudSync.UsageEvery = TimeSpan.FromSeconds(1); mom = await Parent.SignIn("mom" + Guid.NewGuid().ToString("N")); }
    public Task DisposeAsync() { _stop.Cancel(); return Task.CompletedTask; }
    protected Pc NewPc() { var p = new Pc(_stop.Token); _pcs.Add(p); return p; }
    protected static string NewId() => Guid.NewGuid().ToString("N");
    protected async Task Until(Func<Task<bool>> ok, string what)
    {
        for (int i = 0; i < 60; i++) { if (await ok()) return; await Task.Delay(200); }
        Assert.Fail(what + "\n" + string.Join("\n", _pcs.SelectMany(p => p.Log)));
    }
    protected Task Until(Func<bool> ok, string what) => Until(() => Task.FromResult(ok()), what);
}

public class SyncTests : CloudBase
{
    [Fact] public async Task TwoComputersAndPhone_StayTheSame()
    {
        var fid = NewId(); Assert.True(await mom.Create(fid));
        var a = NewPc(); var dan = a.Add("dan", "דן"); dan.DailyMinutes[0] = 60; dan.Hours[6] = [];
        await a.Link(await mom.Code(fid, "device"), "סלון");
        // מחשב שני שכבר הוגדר בו אותו ילד בשם זהה, ועוד ילדה
        var b = NewPc(); b.Add("dan-b", "דן"); b.Add("noa", "נועה"); b.G.Sync(f => f.AddUsage(f.ById("dan-b"), 7, ["x.exe"], DateTimeOffset.UtcNow));
        await Until(async () => (await mom.Read($"families/{fid}/live/users/dan")) is not null, "a uploaded");
        await b.Link(await mom.Code(fid, "device"), "חדר");
        Assert.Null(b.User("dan-b")); Assert.Equal(60, b.User("dan")!.DailyMinutes[0]); Assert.Empty(b.User("dan")!.Hours[6]);
        await Until(() => a.User("noa") is not null, "noa reaches a");
        Assert.True(a.G.Handle(new() { Cmd = "login", UserId = "noa", Password = "1111" }, 1, "Family", false, DateTimeOffset.UtcNow).Ok);   // הסיסמה הסתנכרנה

        // מכסה משותפת: 7 דקות ב-b נספרות ב-a
        await Until(() => a.G.Sync(f => f.UsedToday(f.ById("dan"), DateTimeOffset.UtcNow)) == 7, "shared time");
        a.G.Sync(f => f.AddUsage(f.ById("dan"), 5, [], DateTimeOffset.UtcNow));
        await Until(() => b.G.Sync(f => f.UsedToday(f.ById("dan"), DateTimeOffset.UtcNow)) == 12, "shared time back");

        // שינוי מהטלפון
        var node = Json.From<SyncMap.UserNode>((string)(await mom.Read($"families/{fid}/live/users/dan"))!); node.Policy.DailyMinutes[0] = 90;
        Assert.True(await mom.Write($"families/{fid}/live/users/dan", Json.To(node)));
        await Until(() => a.User("dan")!.DailyMinutes[0] == 90 && b.User("dan")!.DailyMinutes[0] == 90, "phone edit");

        // רשימת התוכנות של כל מחשב מגיעה לשני ולטלפון
        a.G.SetApps(new() { ["Game.exe"] = "Super Game" }); await Until(() => b.G.Sync(f => f.AppName("game.exe")) == "Super Game", "apps list");
        Assert.Contains("Super Game", (string)(await mom.Read($"families/{fid}/live/apps/{a.L.Uid}"))!);

        // נעילה וביטול מהטלפון
        Assert.True(await mom.Write($"families/{fid}/live/overrides/lock/*", Json.To(new Override { Until = DateTimeOffset.UtcNow.AddHours(1) })));
        await Until(() => !a.G.Sync(f => f.Evaluate(f.ById("dan"), DateTimeOffset.UtcNow)).Allowed && !b.G.Sync(f => f.Evaluate(f.ById("dan"), DateTimeOffset.UtcNow)).Allowed, "lock");
        Assert.True(await mom.Write($"families/{fid}/live/overrides/lock/*", null));
        await Until(() => a.G.Sync(f => f.State.Locks.Count) == 0 && b.G.Sync(f => f.State.Locks.Count) == 0, "unlock");

        // בקשה מהילד, אישור מהטלפון, הודעה לילד
        a.G.Handle(new() { Cmd = "logout" }, 1, "Family", false, DateTimeOffset.UtcNow);
        a.G.Handle(new() { Cmd = "login", UserId = "dan", Password = "1111" }, 1, "Family", false, DateTimeOffset.UtcNow);
        Assert.True(a.G.Handle(new() { Cmd = "request", Text = "רק לסיים" }, 1, "Family", false, DateTimeOffset.UtcNow).Ok);
        await Until(async () => await mom.Read($"families/{fid}/live/requests") is JsonObject { Count: 1 }, "request reaches phone");
        var rid = ((JsonObject)(await mom.Read($"families/{fid}/live/requests"))!).First().Key; var g = new Grant { UserId = "dan", Until = DateTimeOffset.UtcNow.AddMinutes(30) };
        Assert.True(await mom.Write($"families/{fid}/live", new JsonObject { ["grants/" + g.Id] = Json.To(g), ["requests/" + rid] = null }, "PATCH"));
        await Until(() => a.G.Sync(f => f.State.Requests.Count == 0 && f.State.Grants.Count == 1) && b.G.Sync(f => f.State.Grants.Count == 1), "approve");
        Assert.Contains(a.G.Handle(new() { Cmd = "status" }, 1, "Family", false, DateTimeOffset.UtcNow).Status!.Notices, n => n.Contains("אישרו"));

        await Until(async () => (string?)await mom.Read($"families/{fid}/live/status/{a.L.Uid}") is { } s && s.Contains("דן"), "phone sees who is signed in");
        await Until(async () => await mom.Read($"families/{fid}/audit") is JsonObject, "audit");
        a.G.Sync(f => f.Alert("דן", "תוכנה חדשה: Steam", DateTimeOffset.UtcNow)); await Until(async () => (string?)await mom.Read($"families/{fid}/live/alerts/{a.L.Uid}") is { } s && s.Contains("Steam"), "alert reaches phone");
        // משימה: דיווח במחשב, אישור בטלפון, שימוש במחשב אחד נספר גם בשני
        a.G.Sync(f => f.ById("dan").Tasks = [new() { Id = "t1", Name = "כלים", Minutes = 20 }]); await Until(() => b.User("dan")!.Tasks.Count == 1, "tasks sync");
        Assert.True(a.G.Handle(new() { Cmd = "taskdone", Value = "t1" }, 1, "Family", false, DateTimeOffset.UtcNow).Ok); await Until(() => b.G.Sync(f => f.State.Requests.Count) == 1, "task request");
        var tq = a.G.Sync(f => f.State.Requests.Single()); var w = new Reward { UserId = "dan", TaskId = "t1", Text = tq.Reason, Minutes = 20, Day = a.G.Sync(f => f.DayOf(DateTimeOffset.UtcNow)) };
        Assert.True(await mom.Write($"families/{fid}/live", new JsonObject { ["rewards/" + w.Id] = Json.To(w), ["requests/" + tq.Id] = null }, "PATCH")); await Until(() => a.G.Sync(f => f.State.Rewards.Count) == 1 && b.G.Sync(f => f.State.Rewards.Count) == 1, "reward");
        Assert.Contains(a.G.Handle(new() { Cmd = "status" }, 1, "Family", false, DateTimeOffset.UtcNow).Status!.Notices, n => n.Contains("כל הכבוד"));
        a.G.Sync(f => { f.State.Rewards[0].UsedDay = f.DayOf(DateTimeOffset.UtcNow); }); await Until(() => b.G.Sync(f => PolicyEngine.Bonus(f.State, "dan", f.DayOf(DateTimeOffset.UtcNow))) == 20, "used everywhere");
        // מחיקת ילד במחשב מגיעה לכולם
        Assert.True((await b.Send(new() { Cmd = "removeuser", Password = "secret1", UserId = "noa" })).Ok);
        await Until(() => a.User("noa") is null, "delete");
        // אין לולאה: אחרי שהכול שקט, שום דבר לא ממשיך להישלח
        await Until(() => SyncMap.Export(a.F).OrderBy(x => x.Key).SequenceEqual(SyncMap.Export(b.F).OrderBy(x => x.Key)), "same everywhere");
    }
}

public class UnlinkTests : CloudBase
{
    [Fact] public async Task RemovedComputerKeepsItsRulesAndStopsSyncing()
    {
        var fid = NewId(); await mom.Create(fid); var a = NewPc(); a.Add("dan", "דן"); await a.Link(await mom.Code(fid, "device"), "סלון");
        await Until(() => a.C.Info.Status == "מחובר", "online");
        Assert.True(await mom.Write($"families/{fid}/devices/{a.L.Uid}", null));
        await Until(() => a.L.FamilyId is null, "dropped"); Assert.NotNull(a.User("dan"));
        await a.Link(await mom.Code(fid, "device"), "שוב"); await Until(() => a.C.Info.Status == "מחובר", "relink");
        Assert.True((await a.Send(new() { Cmd = "cloudunlink", Password = "secret1" })).Ok); Assert.Null(a.L.FamilyId);
        Assert.False(((JsonObject)(await mom.Read($"families/{fid}"))!).ContainsKey("devices"));
    }
}

public class OfflineTests : CloudBase
{
    [Fact] public async Task OfflineEditsAreSentLater()
    {
        var fid = NewId(); await mom.Create(fid); var a = NewPc(); var dan = a.Add("dan", "דן"); await a.Link(await mom.Code(fid, "device"), "סלון");
        await Until(async () => await mom.Read($"families/{fid}/live/users/dan") is not null, "up");
        // מחשב "כבוי" עם אותו קישור: עורכים בלי ענן ואז מדליקים
        var link = Json.From<CloudLink>(Json.To(a.L)); _stop.Cancel();
        var node = Json.From<SyncMap.SettingsNode>("{\"WarnMinutes\":[10]}"); await mom.Write($"families/{fid}/live/settings", Json.To(node));
        a.G.Sync(f => { dan = f.ById("dan"); dan.WeeklyMinutes = 300; });
        using var again = new CancellationTokenSource(); var c = new CloudSync(a.G, new() { ApiKey = "x", DatabaseURL = Db, AuthEmulator = Auth, Namespace = Ns }, link, _ => { }, a.Log.Add); _ = Task.Run(() => c.Run(again.Token));
        await Until(async () => ((string)(await mom.Read($"families/{fid}/live/users/dan"))!).Contains("300"), "local edit sent");
        await Until(() => a.G.Sync(f => f.Config.WarnMinutes.SequenceEqual([10])), "remote edit received"); again.Cancel();
    }
}

public class RulesTests : CloudBase
{
    [Fact] public async Task Rules_StrangersAndDevicesAreLimited()
    {
        var fid = NewId(); Assert.True(await mom.Create(fid)); var a = NewPc(); a.Add("dan", "דן"); await a.Link(await mom.Code(fid, "device"), "סלון");
        var eve = await Parent.SignIn("eve" + NewId());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => eve.Read("families/" + fid));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => eve.Read("families"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => eve.Read("joinCodes"));
        Assert.False(await eve.Write($"families/{fid}/live/settings", "x")); Assert.False(await eve.Create(fid));
        Assert.False(await eve.Write($"families/{fid}/parents/{eve.Uid}", new { email = "e" }));
        Assert.False(await eve.Write("joinCodes/AAAABBBB", new { fid, kind = "parent", exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds() }));
        Assert.False(await mom.Write("joinCodes/AAAABBBC", new { fid, kind = "parent", exp = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds() }));
        // קוד של מחשב לא הופך אותך להורה; קוד הורה כן
        var dev = await mom.Code(fid, "device"); Assert.False(await eve.Write($"families/{fid}/parents/{eve.Uid}", new { email = "e", code = dev }));
        var par = await mom.Code(fid, "parent"); Assert.True(await eve.Write($"families/{fid}/parents/{eve.Uid}", new { email = "e", code = par }));
        Assert.NotNull(await eve.Read("families/" + fid));
        // המחשב לא יכול למנות הורים, ליצור קודים או ליצור משפחה
        var pc = new Parent { Uid = a.L.Uid }; var t = await (await Http.PostAsJsonAsync($"{Auth}/securetoken.googleapis.com/v1/token?key=x", new { grant_type = "refresh_token", refresh_token = a.L.RefreshToken })).Content.ReadFromJsonAsync<JsonNode>(); pc.Token = (string)t!["id_token"]!;
        _ = await pc.Read($"families/{fid}/live");      // קריאה מותרת, לא נזרקת שגיאה
        var par2 = await mom.Code(fid, "parent"); Assert.False(await pc.Write($"families/{fid}/parents/{pc.Uid}", new { email = "e", code = par2 }));
        Assert.False(await pc.Write($"families/{fid}/parents/{mom.Uid}", null)); Assert.False(await pc.Create(NewId()));
        Assert.False(await pc.Write("joinCodes/AAAABBBD", new { fid, kind = "parent", exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds() }));
        var bad = NewPc(); Assert.False((await bad.Send(new() { Cmd = "cloudlink", Password = "secret1", Value = "ZZZZZZZZ", Text = "x" })).Ok);
        Assert.False((await bad.Send(new() { Cmd = "cloudlink", Password = "nope", Value = await mom.Code(fid, "device"), Text = "x" })).Ok); Assert.Null(bad.L.FamilyId);
    }
}

public class BadDataTests : CloudBase
{
    [Fact] public async Task BadDataFromCloudIsIgnored()
    {
        var fid = NewId(); await mom.Create(fid); var a = NewPc(); a.Add("dan", "דן"); await a.Link(await mom.Code(fid, "device"), "סלון");
        await Until(async () => await mom.Read($"families/{fid}/live/users/dan") is not null, "up");
        foreach (var bad in new[] { "garbage", "{}", "{\"Policy\":null}", "{\"Policy\":{\"Id\":\"other\",\"DisplayName\":\"x\"}}" }) await mom.Write($"families/{fid}/live/users/dan", bad);
        await mom.Write($"families/{fid}/live/overrides/lock/*", Json.To(new Override { Until = DateTimeOffset.UtcNow.AddHours(1) }));
        await Until(() => a.G.Sync(f => f.State.Locks.Count) == 1, "still alive"); Assert.Equal("דן", a.User("dan")!.DisplayName);
    }
}

public class PhoneFormatTests
{
    [Fact] public void SameHolidaysOnPhoneAndComputer() =>
        Assert.Equal(string.Concat(Enumerable.Range(0, 3653).Select(i => HebrewDays.Index(new(), new DateTime(2026, 1, 1).AddDays(i)))), Node("test/sample.mjs days").Trim());

    [Fact] public void SameShabbatTimesOnPhoneAndComputer() =>
        Assert.Equal(string.Join("\n", Shabbat.Cities.Select(c => c.Name + ":" + string.Join(",", Enumerable.Range(0, 366).Select(i => new DateTime(2027, 1, 1).AddDays(i)).Select(d => $"{Shabbat.EntryUtc(d, c)}-{Shabbat.ExitUtc(d, c)}")))), Node("test/sample.mjs shabbat").Trim());

    static string Node(string args)
    {
        var dir = AppContext.BaseDirectory; while (!Directory.Exists(Path.Combine(dir, "phone"))) dir = Path.GetDirectoryName(dir)!;
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("node", args) { WorkingDirectory = Path.Combine(dir, "phone"), RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 })!;
        return p.StandardOutput.ReadToEnd();
    }

    /// <summary>מה שהטלפון כותב באמת (phone/src/model.js) נקרא כאן, וסיסמה שנקבעה בטלפון עובדת במחשב.</summary>
    [Fact] public void PhoneWritesWhatComputersRead()
    {
        var all = JsonNode.Parse(Node("test/sample.mjs"))!.AsObject();
        Assert.Equal(7, all.Count);
        foreach (var (path, v) in all) Assert.NotNull(SyncMap.Normalize(path, (string)v!));
        var u = Json.From<SyncMap.UserNode>((string)all["users/dan"]!);
        Assert.True(Passwords.Verify("סוד1234", u.Hash)); Assert.False(Passwords.Verify("אחר", u.Hash));
        Assert.Empty(u.Policy.Hours[6]); Assert.Equal(new TimeRange(900, 1440), u.Policy.Hours[0][0]); Assert.Equal(45, u.Policy.DailyMinutes[0]); Assert.Null(u.Policy.Apps[0].DailyMinutes); Assert.True(u.Policy is { TimeUp: TimeUp.Limit, TimeUpApps: TimeUpApps.Only, HolidaysLikeShabbat: true }); Assert.Equal(["word.exe"], u.Policy.TimeUpList); Assert.True(u.Policy is { ShabbatBefore: 30, ShabbatAfter: null, HomeworkCounts: false }); Assert.Equal("חיפה", Json.From<SyncMap.SettingsNode>((string)all["settings"]!).City);
        Assert.Equal(GrantKind.App, Json.From<Grant>((string)all["grants/g1"]!).Kind); Assert.Equal(GrantKind.Site, Json.From<Grant>((string)all["grants/g2"]!).Kind);
        Assert.True(u.Policy is { Sites: SiteMode.Only, SafeSearch: true, SafeYoutube: false, Images: ImageLevel.Strict }); Assert.True(u.Policy.Tasks.Single() is { Name: "כלים", Minutes: 20, Once: true }); Assert.True(Json.From<Reward>((string)all["rewards/w1"]!) is { UserId: "dan", TaskId: "t1", Minutes: 20, Day: "2026-12-23", UsedDay: "" }); Assert.Equal(["wikipedia.org", "example.co.il"], u.Policy.AllowedSites); Assert.Equal(["games"], u.Policy.BlockedTopics); Assert.True(Json.From<SyncMap.SettingsNode>((string)all["settings"]!).Networks!.Single() is { Provider: "netfree", FilterToo: true });
        // אותם נושאים ושירותי סינון בטלפון ובמחשב
        var js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../phone/src/model.js")); foreach (var t in Topics.All) Assert.Contains($"{t.Id}: '{t.Name}'", js); foreach (var k in Enum.GetNames<GrantKind>()) Assert.Contains($"{k}: '", js); foreach (var k in Enum.GetNames<ImageLevel>()) Assert.Contains($"{k}: '", js); foreach (var x in Providers.All) Assert.Contains($"{x.Id}: '{x.Name}'", js);
    }
}
