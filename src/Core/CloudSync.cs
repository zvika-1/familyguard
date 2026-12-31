using System.Text.Json.Nodes;
namespace FamilyGuard.Core;

/// <summary>
/// מסנכרן את המחשב עם המשפחה. לכל פריט משווים מקומי, ענן, והמצב האחרון המוסכם (Base):
/// השתנה רק בענן = מקבלים. השתנה רק כאן = שולחים. השתנה בשניהם = מה שנעשה כאן נשלח אחרון.
/// בלי אינטרנט המחשב ממשיך לאכוף לפי מה שיש לו.
/// </summary>
public class CloudSync(Guard guard, CloudConfig cfg, CloudLink link, Action<CloudLink> save, Action<string> log)
{
    readonly CloudClient _http = new(cfg);
    readonly SemaphoreSlim _one = new(1, 1);
    CancellationTokenSource _restart = new();
    JsonNode? _live; bool _ready;
    string _status = "";
    public static string Version = "";

    string _sentApps = "", _sentAlerts = "";

    /// <summary>גרסה חדשה מוסיפה שדות. בלי זה כל הפריטים היו נראים כאילו שונו כאן, ודורסים שינוי מהטלפון.</summary>
    static void Upgrade(CloudLink l) { foreach (var (p, v) in l.Base.ToList()) l.Base[p] = SyncMap.Normalize(p, v) ?? v; }

    public CloudInfo Info => new(cfg.Ready, link.FamilyId is not null, link.ComputerName, link.FamilyId is null ? "" : _ready ? "מחובר" : _status == "" ? "מתחבר..." : _status);

    string Fam(string rest = "") => $"families/{link.FamilyId}{(rest == "" ? "" : "/" + rest)}";

    // ---------- חיבור וניתוק ----------

    public async Task Link(string code, string computer, CancellationToken ct)
    {
        if (!cfg.Ready) throw new UserError("הסנכרון עוד לא הופעל בגרסה הזאת");
        code = Passwords.NormalizeRecovery(code);
        computer = computer.Trim();
        if (code.Length != 8) throw new UserError("הקוד צריך להיות בן 8 תווים");
        if (computer.Length is 0 or > 60) throw new UserError("צריך שם למחשב");
        await _one.WaitAsync(ct);
        try
        {
            if (link.FamilyId is not null) throw new UserError("המחשב כבר מחובר למשפחה");
            _http.ForgetToken();
            var (uid, refresh) = await _http.SignUp(ct);
            var j = await _http.Get("joinCodes/" + code, refresh, ct);
            if (j is null || (string?)j["kind"] != "device")          // את התוקף בודקים החוקים בענן, לפי השעון שלהם
                throw new UserError("הקוד לא נכון או שפג תוקפו. צרו קוד חדש בטלפון");
            var fid = (string)j["fid"]!;
            await _http.Put($"families/{fid}/devices/{uid}", new JsonObject { ["name"] = computer, ["code"] = code, ["at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, refresh, ct);
            await _http.Put("joinCodes/" + code, null, refresh, ct);
            (link.FamilyId, link.Uid, link.RefreshToken, link.ComputerName) = (fid, uid, refresh, computer);
            link.Base.Clear(); link.AuditSent = DateTimeOffset.UtcNow;
            var live = await _http.Get(Fam("live"), refresh, ct);
            // בחיבור ראשון מה שבענן קובע, ומה שיש רק כאן מתווסף
            guard.Sync(f => { AdoptIds(f, live); Merge(f, live, cloudWins: true); });
            save(link);
        }
        catch (HttpRequestException e) { log("cloud link: " + e.Message); throw new UserError("אין חיבור לענן. בדקו את האינטרנט ונסו שוב"); }
        catch (CloudException e) { log("cloud link: " + e.Message); throw new UserError("הענן דחה את החיבור. צרו קוד חדש בטלפון ונסו שוב"); }
        finally { _one.Release(); }
        Restart();
    }

    public async Task Unlink(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (link.FamilyId is null) return;
            try { await _http.Put(Fam("live/status/" + link.Uid), null, link.RefreshToken, ct); await _http.Put(Fam("live/apps/" + link.Uid), null, link.RefreshToken, ct); await _http.Put(Fam("live/alerts/" + link.Uid), null, link.RefreshToken, ct); await _http.Put(Fam("devices/" + link.Uid), null, link.RefreshToken, ct); }
            catch (Exception e) when (e is HttpRequestException or CloudException) { log("cloud unlink: " + e.Message); }   // גם בלי רשת מתנתקים
            Drop();
        }
        finally { _one.Release(); }
        Restart();
    }

    void Drop()
    {
        link.FamilyId = null; link.RefreshToken = ""; link.Base.Clear(); _http.ForgetToken();
        guard.Sync(f => { f.State.OtherUsage.Clear(); f.State.OtherApps.Clear(); });
        save(link);
    }

    void Restart() { _ready = false; _status = _sentApps = _sentAlerts = ""; var old = _restart; _restart = new(); old.Cancel(); }

    /// <summary>אותו ילד הוגדר גם במחשב הזה וגם בענן, עם אותו שם: מאחדים אותם, כולל הזמן שכבר נספר.</summary>
    static void AdoptIds(Family f, JsonNode? live)
    {
        if (live?["users"] is not JsonObject users) return;
        foreach (var (id, v) in users)
        {
            if (v is null || SyncMap.Normalize("users/" + id, (string)v!) is not { } json) continue;
            var name = Json.From<SyncMap.UserNode>(json).Policy.DisplayName;
            if (f.Config.Users.FirstOrDefault(u => u.DisplayName == name && u.Id != id) is { } mine) f.ChangeId(mine, id);
        }
    }

    // ---------- לולאות ----------

    public async Task Run(CancellationToken stop)
    {
        int fails = 0;
        Upgrade(link);
        while (!stop.IsCancellationRequested)
        {
            var restart = _restart.Token;                // נשמר בצד, כי Restart מחליף אותו
            using var ct = CancellationTokenSource.CreateLinkedTokenSource(stop, restart);
            try
            {
                if (link.FamilyId is null) { await Task.Delay(Timeout.Infinite, ct.Token); continue; }
                var push = PushLoop(ct.Token);
                try
                {
                    await foreach (var live in _http.Listen(Fam("live"), link.RefreshToken, ct.Token))
                    {
                        await Locked(() => { _live = live; _ready = true; fails = 0; guard.Sync(f => Merge(f, live, false)); save(link); return Task.CompletedTask; }, ct.Token);
                    }
                }
                finally { _ready = false; ct.Cancel(); try { await push; } catch (OperationCanceledException) { } }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested || restart.IsCancellationRequested) { fails = 0; continue; }
            catch (CloudException e) when (e.Denied)
            {
                if (await Removed(stop)) { log("cloud: המחשב הוסר מהמשפחה"); await Locked(() => { Drop(); return Task.CompletedTask; }, stop); continue; }
            }
            catch (Exception e) when (e is HttpRequestException or CloudException or IOException or OperationCanceledException or System.Text.Json.JsonException)
            {
                if (fails == 0) log("cloud: " + e.Message);
                _status = "אין חיבור לענן, מנסה שוב";
            }
            catch (Exception e) { log("cloud: " + e); _status = "תקלה בסנכרון"; }
            _ready = false;
            try { using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop, restart); await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 2 << Math.Min(fails++, 5))), wait.Token); } catch (OperationCanceledException) { }
        }
    }

    /// <summary>מוודא בכניסה חדשה שבאמת הוסרנו, ולא שרק פגה הכניסה. בספק נשארים מחוברים.</summary>
    async Task<bool> Removed(CancellationToken ct)
    {
        _http.ForgetToken();
        try { await _http.Get(Fam("name"), link.RefreshToken, ct); return false; }
        catch (CloudException e) { return e.Denied; }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return false; }
    }

    async Task Locked(Func<Task> a, CancellationToken ct) { await _one.WaitAsync(ct); try { await a(); } finally { _one.Release(); } }

    async Task PushLoop(CancellationToken ct)
    {
        var lastUsage = DateTimeOffset.MinValue; string lastStatus = "", lastError = "";
        while (true)
        {
            await Task.Delay(1000, ct);
            if (!_ready) continue;
            try
            {
                await Locked(() => PushChanges(ct), ct);
                var now = DateTimeOffset.UtcNow;
                var who = guard.Sync(f => guard.SignedInNames());
                if (now - lastUsage >= UsageEvery || who != lastStatus)
                {
                    await PushUsage(who, now, ct);
                    (lastUsage, lastStatus) = (now, who);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (e is CloudException { Denied: true }) _http.ForgetToken();       // למשל אם שעון המחשב הוזז
                if (e.Message != lastError) log("cloud push: " + (lastError = e.Message));
                await Task.Delay(5000, ct);
            }
        }
    }
    internal static TimeSpan UsageEvery = TimeSpan.FromSeconds(60);

    async Task PushChanges(CancellationToken ct)
    {
        var mine = guard.Sync(SyncMap.Export);
        var patch = new JsonObject();
        foreach (var p in mine.Keys.Union(link.Base.Keys)) if (mine.GetValueOrDefault(p) != link.Base.GetValueOrDefault(p)) patch[p] = mine.GetValueOrDefault(p);
        if (patch.Count == 0) return;
        await _http.Patch(Fam("live"), patch, link.RefreshToken, ct);
        foreach (var p in patch.Select(x => x.Key)) if (mine.TryGetValue(p, out var v)) link.Base[p] = v; else link.Base.Remove(p);
        save(link);
    }

    async Task PushUsage(string who, DateTimeOffset now, CancellationToken ct)
    {
        var (usage, audit, days) = guard.Sync(f =>
        {
            var today = f.DayOf(now); var keep = Enumerable.Range(0, 8).Select(i => f.DayOf(now.AddDays(-i))).ToHashSet();
            // היום ואתמול, כדי שהדקות האחרונות לפני חצות לא יאבדו
            var u = f.State.Usage.SelectMany(x => x.Value.Where(d => d.Key == today || d.Key == f.DayOf(now.AddDays(-1))).Select(d => (Path: $"{d.Key}/{x.Key}/{link.Uid}", Json: Json.To(d.Value), Light: Json.To(d.Value.WithoutSites())))).ToList();
            var a = f.State.Audit.Where(x => x.At > link.AuditSent).OrderBy(x => x.At).Take(200).Select(x => (Day: f.DayOf(x.At), x.At, Json: Json.To(x))).ToList();
            return (u, a, keep);
        });
        var patch = new JsonObject { ["live/status/" + link.Uid] = Json.To(new { At = now, User = who, Version, guard.Network, guard.SiteProblem, guard.ImageProblem }) };
        foreach (var u in usage) { patch["live/usage/" + u.Path] = u.Light; patch["history/" + u.Path] = u.Json; }
        var apps = guard.Sync(f => Json.To(AppNames.Mine(f.State)));
        if (apps != _sentApps) patch["live/apps/" + link.Uid] = apps;
        var alerts = guard.Sync(f => Json.To(f.Alerts(now)));
        if (alerts != _sentAlerts) patch["live/alerts/" + link.Uid] = alerts;
        int n = 0;
        foreach (var a in audit) patch[$"audit/{a.Day}/{link.Uid}/{a.At.ToUnixTimeMilliseconds()}-{n++}"] = a.Json;
        // מהמצב החי מוחקים שימוש ישן מעל שבוע; ההיסטוריה נשארת חודשיים
        if (_live?["usage"] is JsonObject old)
            foreach (var (day, users) in old) if (!days.Contains(day) && users is JsonObject uo) foreach (var (uid, devs) in uo) if (devs?[link.Uid] is not null) patch[$"live/usage/{day}/{uid}/{link.Uid}"] = null;
        await _http.Patch(Fam(), patch, link.RefreshToken, ct);
        (_sentApps, _sentAlerts) = (apps, alerts);
        if (audit.Count > 0) { link.AuditSent = audit[^1].At; save(link); }
        await Expire(now, ct);
    }

    string _expired = "";
    /// <summary>פעם ביום: מוחק מהענן היסטוריה ויומן מעל חודשיים.</summary>
    async Task Expire(DateTimeOffset now, CancellationToken ct)
    {
        var (today, limit) = guard.Sync(f => (f.DayOf(now), f.DayOf(now.AddDays(-f.Config.RetentionDays))));
        if (_expired == today) return;
        var patch = new JsonObject();
        foreach (var root in new[] { "history", "audit" })
            if (await _http.Get(Fam(root), link.RefreshToken, ct, shallow: true) is JsonObject o)
                foreach (var (day, _) in o) if (string.CompareOrdinal(day, limit) < 0) patch[$"{root}/{day}"] = null;
        if (patch.Count > 0) await _http.Patch(Fam(), patch, link.RefreshToken, ct);
        _expired = today;
    }

    // ---------- מיזוג ----------

    void Merge(Family f, JsonNode? live, bool cloudWins)
    {
        var cloud = Flatten(live);
        var mine = SyncMap.Export(f);
        foreach (var p in cloud.Keys.Union(link.Base.Keys).ToList())
        {
            string? c = cloud.GetValueOrDefault(p), b = link.Base.GetValueOrDefault(p), m = mine.GetValueOrDefault(p);
            if (c == b && !cloudWins) continue;
            if (c == "") { log("cloud: פריט לא תקין " + p); continue; }
            if (m != c && (cloudWins || m == b)) { SyncMap.Import(f, p, c); guard.OnRemote(p, c, m); }
            if (c is null) link.Base.Remove(p); else link.Base[p] = c;
        }
        OtherApps(f, live);
        // שימוש במחשבים אחרים נספר במכסה המשותפת
        f.State.OtherUsage.Clear();
        if (live?["usage"] is JsonObject days)
            foreach (var (day, users) in days) if (users is JsonObject uo) foreach (var (uid, devs) in uo) if (devs is JsonObject dv) foreach (var (dev, v) in dv)
            {
                if (dev == link.Uid || v is null) continue;
                try { f.State.AddOther(uid, day, Json.From<DayUsage>((string)v!)); } catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
            }
    }

    /// <summary>התוכנות שמותקנות במחשבים האחרים, כדי שאפשר יהיה לבחור גם אותן.</summary>
    void OtherApps(Family f, JsonNode? live)
    {
        f.State.OtherApps.Clear();
        if (live?["apps"] is not JsonObject devs) return;
        foreach (var (dev, v) in devs)
        {
            if (dev == link.Uid || v is null) continue;
            try { foreach (var (exe, name) in Json.From<Dictionary<string, string>>((string)v!).Take(900)) f.State.OtherApps.TryAdd(PolicyEngine.NormalizeExe(exe), Family.Cut(name ?? exe, 80)); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
        }
    }

    static Dictionary<string, string> Flatten(JsonNode? live)
    {
        var d = new Dictionary<string, string>();
        void Walk(string path, JsonNode? n)
        {
            if (n is JsonObject o) { foreach (var (k, v) in o) Walk(path == "" ? k : path + "/" + k, v); return; }
            if (n is JsonValue v2 && v2.TryGetValue<string>(out var s)) d[path] = SyncMap.Normalize(path, s) ?? "";
        }
        if (live is JsonObject r) foreach (var k in new[] { "users", "settings", "grants", "requests", "rewards", "overrides" }) if (r[k] is { } n) Walk(k, n);
        return d;
    }
}

public record CloudInfo(bool Available, bool Linked, string Computer, string Status);
