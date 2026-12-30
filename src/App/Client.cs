using System.IO.Pipes;
using System.Text;
using FamilyGuard.Core;
namespace FamilyGuard.App;

public interface IClient { Task<Response> Send(Request r); }

public class PipeClient : IClient
{
    public async Task<Response> Send(Request r)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(r.Cmd.StartsWith("cloud") ? 45 : 8));
            await using var p = new NamedPipeClientStream(".", "FamilyGuard", PipeDirection.InOut, PipeOptions.Asynchronous);
            await p.ConnectAsync(3000, cts.Token);
            await p.WriteAsync(Encoding.UTF8.GetBytes(Json.To(r) + "\n"), cts.Token);
            using var reader = new StreamReader(p, Encoding.UTF8);
            var line = await reader.ReadLineAsync(cts.Token);
            return line is null ? NoService : Json.From<Response>(line);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        { return NoService; }
    }
    static Response NoService => Response.Fail("אין קשר לשירות של Family Guard. נסו להפעיל מחדש את המחשב");
}

/// <summary>מצב הדגמה (--demo): אותו מנוע, בלי לגעת במחשב.</summary>
public class DemoClient : IClient, IPlatform
{
    readonly Guard _guard;
    public string User; public bool Admin;
    public UserPolicy ByName(string n) => Family.Config.Users.First(u => u.DisplayName == n);
    public Family Family { get; }

    /// <summary>לבדיקת המסכים: סנכרון מוגדר, אבל הענן לא עונה.</summary>
    public void FakeCloud(CloudLink link) => _guard.Cloud = new(_guard, new() { ApiKey = "x", DatabaseURL = "http://127.0.0.1:1", AuthEmulator = "http://127.0.0.1:1" }, link, _ => { }, _ => { });

    public DemoClient(string user = "Family", bool admin = false, bool setUp = true)
    {
        (User, Admin) = (user, admin);
        Family = new(new(), new());
        _guard = new(Family, this, () => { }, () => { });
        if (!setUp) return;
        var now = DateTimeOffset.Now;
        Family.SetUp("123456", now);
        var dan = new UserPolicy { DisplayName = "דן", WeeklyMinutes = 720 };
        for (int d = 0; d < 7; d++) dan.DailyMinutes[d] = d is 5 ? 60 : 120;
        dan.Hours[6] = [];
        dan.Apps = [new() { Exe = "roblox.exe", DailyMinutes = 45 }, new() { Exe = "utorrent.exe" }];
        dan.HomeworkApps = ["winword.exe"];
        Family.SetApps(new() { ["winword.exe"] = "Word", ["chrome.exe"] = "Google Chrome", ["calculatorapp.exe"] = "Calculator", ["roblox.exe"] = "Roblox Player", ["mspaint.exe"] = "Paint", ["game.exe"] = "Super Game" });
        var noa = new UserPolicy { DisplayName = "נועה", Theme = "kids", InternetEnabled = false };
        for (int d = 0; d < 7; d++) noa.DailyMinutes[d] = 45;
        var guest = new UserPolicy { DisplayName = "אורח", Role = Role.Guest };
        foreach (var u in new[] { dan, noa, guest }) Family.SaveUser(u, u.Role == Role.Guest ? null : "1234", now);
        if (now.DayOfWeek == DayOfWeek.Saturday) dan.Hours.Clear();
        Family.AddUsage(dan, 38, ["roblox.exe"], now); Family.AddUsage(dan, 17, ["winword.exe"], now);
        Family.AddUsage(noa, 20, ["mspaint.exe"], now);
        Family.AddRequest(noa, GrantKind.Internet, "", "צריכה לחפש חומר לעבודה", now);
    }

    public Task<Response> Send(Request r) => Reply(r);

    async Task<Response> Reply(Request r) => Json.From<Response>(Json.To(await _guard.HandleAsync(r, 1, User, Admin, DateTimeOffset.Now, default)));

    IReadOnlyList<Session> IPlatform.ActiveSessions() => [];
    IReadOnlyList<Proc> IPlatform.Processes(int s) => [];
    void IPlatform.Kill(int pid) { }
    void IPlatform.Disconnect(int s) { }
    void IPlatform.ShowMessage(int s, string t) { }
    void IPlatform.SetInternetBlocked(string u, bool b) { }
    void IPlatform.SetTaskManagerBlocked(string u, bool b) { }
    public NetworkInfo? Net = new("demo", "הרשת בבית", ""); public List<SiteHit> Hits = []; public string? Problem;
    void IPlatform.SetSites(string u, SiteRules? r) { }
    string? IPlatform.SiteProblem => Problem;
    IReadOnlyList<SiteHit> IPlatform.TakeSites() { var h = Hits; Hits = []; return h; }
    NetworkInfo? IPlatform.Network => Net;
    void IPlatform.StartUi(int s) { }
    void IPlatform.CreateFamilyAccount(string n) { }
}
