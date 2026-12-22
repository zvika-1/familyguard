using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace FamilyGuard.Core;

/// <summary>גישה ל-Firebase בלי ספריות: כניסה אנונימית של המחשב, קריאה, כתיבה והאזנה.</summary>
public class CloudClient(CloudConfig cfg)
{
    readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    string? _token; DateTimeOffset _tokenEnd;

    string AuthBase => cfg.AuthEmulator is { } e ? e + "/identitytoolkit.googleapis.com" : "https://identitytoolkit.googleapis.com";
    string TokenBase => cfg.AuthEmulator is { } e ? e + "/securetoken.googleapis.com" : "https://securetoken.googleapis.com";

    public async Task<(string Uid, string Refresh)> SignUp(CancellationToken ct)
    {
        var j = await Call(HttpMethod.Post, $"{AuthBase}/v1/accounts:signUp?key={cfg.ApiKey}", """{"returnSecureToken":true}""", ct);
        Keep((string)j!["idToken"]!, (string)j["expiresIn"]!);
        return ((string)j["localId"]!, (string)j["refreshToken"]!);
    }

    void Keep(string token, string seconds) => (_token, _tokenEnd) = (token, DateTimeOffset.UtcNow.AddSeconds(int.Parse(seconds) - 300));
    public void ForgetToken() => _token = null;

    async Task<string> Token(string refresh, CancellationToken ct)
    {
        if (_token is not null && DateTimeOffset.UtcNow < _tokenEnd) return _token;
        var j = await Call(HttpMethod.Post, $"{TokenBase}/v1/token?key={cfg.ApiKey}", Json.To(new { grant_type = "refresh_token", refresh_token = refresh }), ct);
        Keep((string)j!["id_token"]!, (string)j["expires_in"]!);
        return _token!;
    }

    async Task<string> Url(string path, string refresh, CancellationToken ct, string extra = "") =>
        $"{cfg.DatabaseURL.TrimEnd('/')}/{path}.json?auth={await Token(refresh, ct)}{(cfg.Namespace is { } n ? "&ns=" + n : "")}{extra}";

    /// <param name="shallow">רק שמות המפתחות, בלי להוריד את התוכן.</param>
    public async Task<JsonNode?> Get(string path, string refresh, CancellationToken ct, bool shallow = false) => await Call(HttpMethod.Get, await Url(path, refresh, ct, shallow ? "&shallow=true" : ""), null, ct);
    public async Task Put(string path, JsonNode? value, string refresh, CancellationToken ct) =>
        await Call(HttpMethod.Put, await Url(path, refresh, ct, "&print=silent"), value?.ToJsonString() ?? "null", ct);
    /// <summary>כמה נתיבים יחד: או שכולם נכתבים או שאף אחד לא.</summary>
    public async Task Patch(string path, JsonObject values, string refresh, CancellationToken ct) =>
        await Call(HttpMethod.Patch, await Url(path, refresh, ct, "&print=silent"), values.ToJsonString(), ct);

    async Task<JsonNode?> Call(HttpMethod m, string url, string? body, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(m, url);
        if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        try
        {
            using var res = await _http.SendAsync(req, cts.Token);
            var text = await res.Content.ReadAsStringAsync(cts.Token);
            if (!res.IsSuccessStatusCode) throw new CloudException(res.StatusCode, Short(text));
            return text.Length == 0 ? null : JsonNode.Parse(text);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new HttpRequestException("הענן לא ענה בזמן"); }
    }
    static string Short(string s) => s.Length > 200 ? s[..200] : s;

    /// <summary>מאזין לנתיב. מחזיר את התוכן המלא אחרי כל שינוי. מסתיים כשהחיבור נסגר או שההרשאה פגה.</summary>
    public async IAsyncEnumerable<JsonNode?> Listen(string path, string refresh, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, await Url(path, refresh, ct));
        req.Headers.Accept.Add(new("text/event-stream"));
        using var open = CancellationTokenSource.CreateLinkedTokenSource(ct);
        open.CancelAfter(TimeSpan.FromSeconds(20));
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, open.Token);
        if (!res.IsSuccessStatusCode) throw new CloudException(res.StatusCode, Short(await res.Content.ReadAsStringAsync(ct)));
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
        JsonNode? root = null; string ev = "";
        while (true)
        {
            string? line;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                idle.CancelAfter(TimeSpan.FromSeconds(75));        // Firebase שולח סימן חיים כל 30 שניות
                line = await reader.ReadLineAsync(idle.Token);
            }
            if (line is null) yield break;
            if (line.StartsWith("event:")) { ev = line[6..].Trim(); continue; }
            if (!line.StartsWith("data:")) continue;
            if (ev == "cancel") throw new CloudException(HttpStatusCode.Unauthorized, "ההרשאה בוטלה");
            if (ev == "auth_revoked") { ForgetToken(); yield break; }
            if (ev is not ("put" or "patch")) continue;
            var d = JsonNode.Parse(line[5..])!;
            var at = ((string)d["path"]!).Split('/', StringSplitOptions.RemoveEmptyEntries);
            var data = d["data"]; d.AsObject().Remove("data");
            if (ev == "put") Set(ref root, at, data);
            else foreach (var (k, v) in data!.AsObject().ToList()) { data.AsObject().Remove(k); Set(ref root, [.. at, .. k.Split('/', StringSplitOptions.RemoveEmptyEntries)], v); }
            yield return root;
        }
    }

    internal static void Set(ref JsonNode? root, string[] path, JsonNode? value)
    {
        if (path.Length == 0) { root = value; return; }
        if (root is not JsonObject) { if (value is null) return; root = new JsonObject(); }
        var o = root.AsObject();
        foreach (var k in path[..^1])
        {
            if (o[k] is not JsonObject c) { if (value is null) return; o[k] = c = new JsonObject(); }
            o = c;
        }
        if (value is null) o.Remove(path[^1]); else o[path[^1]] = value;
    }
}

public class CloudException(HttpStatusCode code, string body) : Exception($"{(int)code}: {body}")
{
    public HttpStatusCode Code { get; } = code;
    /// <summary>אין לנו יותר גישה (למשל ההורה הסיר את המחשב), בניגוד לתקלת רשת.</summary>
    public bool Denied => Code is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
}
