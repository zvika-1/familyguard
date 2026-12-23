using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
namespace FamilyGuard.App;

/// <summary>בודק אם יש גרסה חדשה, מוריד את קובץ ההתקנה ופותח אותו.</summary>
public static class Updater
{
    public const string Info = "https://zvika-1.github.io/familyguard/version.json", Trusted = "https://github.com/zvika-1/familyguard/releases/download/";
    public static HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    public static Action<string> Open = f => Process.Start(new ProcessStartInfo(f) { UseShellExecute = true });
    public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    public static Version Current => new(typeof(Updater).Assembly.GetName().Version!.ToString(3));

    public record Release(string Version, string Exe, string Sha256);

    /// <summary>null = כבר מותקנת הגרסה האחרונה.</summary>
    public static async Task<Release?> Check()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var json = await Http.GetStringAsync(Info + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds(), cts.Token);
        var r = JsonSerializer.Deserialize<Release>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        return r is not null && Version.TryParse(r.Version, out var v) && v > Current ? r : null;
    }

    /// <summary>מוריד לתיקיית ההורדות, ופותח רק אם הקובץ זהה למה שפורסם.</summary>
    public static async Task Install(Release r, Action<int> progress)
    {
        if (!r.Exe.StartsWith(Trusted, StringComparison.Ordinal)) throw new InvalidDataException("כתובת לא מוכרת");
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, $"FamilyGuard-Setup-{Version.Parse(r.Version)}.exe");
        using (var res = await Http.GetAsync(r.Exe, HttpCompletionOption.ResponseHeadersRead))
        {
            res.EnsureSuccessStatusCode();
            var total = res.Content.Headers.ContentLength ?? 0; long done = 0; int n; var buf = new byte[1 << 16];
            await using var from = await res.Content.ReadAsStreamAsync(); await using var to = File.Create(file);
            while ((n = await from.ReadAsync(buf)) > 0) { await to.WriteAsync(buf.AsMemory(0, n)); done += n; if (total > 0) progress((int)(done * 100 / total)); }
        }
        await using (var f = File.OpenRead(file))
            if (!Convert.ToHexString(await SHA256.HashDataAsync(f)).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) { f.Close(); File.Delete(file); throw new InvalidDataException("הקובץ שירד לא תקין. נסו שוב"); }
        Open(file);
    }
}
