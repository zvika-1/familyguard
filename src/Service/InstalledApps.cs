using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
namespace FamilyGuard.Service;

/// <summary>
/// התוכנות המותקנות, בשם שמופיע בתפריט "התחל". השירות סורק בעצמו ולא שואל את המסך של הילד.
/// קיצורי דרך של ילדים רק נקראים: לא ניגשים לקובץ שהם מצביעים עליו.
/// </summary>
static partial class InstalledApps
{
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    { "msiexec.exe", "rundll32.exe", "hh.exe", "explorer.exe", "control.exe", "mmc.exe", "cscript.exe", "wscript.exe", "chrome_proxy.exe", "msedge_proxy.exe", "update.exe", "conhost.exe",
      "familyguard.app.exe", "familyguard.service.exe", "searchhost.exe", "lockapp.exe", "wt.exe", "dfrgui.exe", "cleanmgr.exe", "msconfig.exe", "msinfo32.exe", "recoverydrive.exe", "psr.exe", "iscsicpl.exe", "odbcad32.exe", "mdsched.exe", "iediagcmd.exe", "wabmig.exe" };
    [GeneratedRegex(@"unins|setup\b|\binstall|הסרת|release notes|read ?me|\bhelp\b|\bmanual\b|documentation|crash ?report|repair", RegexOptions.IgnoreCase)] private static partial Regex Junk();
    [GeneratedRegex(@"--processStart[= ]+""?([^""\s]+\.exe)", RegexOptions.IgnoreCase)] private static partial Regex Squirrel();

    public static Dictionary<string, string> Scan(Action<string> log)
    {
        var found = new Dictionary<string, (string Name, int Rank)>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path, string? name, int rank)
        {
            var exe = Path.GetFileName(path?.Trim().Trim('"') ?? ""); name = name?.Trim();
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(name) || Skip.Contains(exe) || Junk().IsMatch(name) || Junk().IsMatch(exe) || path!.Contains(@"\Windows\Installer\", StringComparison.OrdinalIgnoreCase)) return;
            // כמה קיצורים לאותה תוכנה: השם מהמקור הטוב ביותר, ומתוכם הקצר
            if (!found.TryGetValue(exe, out var old) || rank < old.Rank || (rank == old.Rank && name.Length < old.Name.Length)) found[exe] = (name, rank);
        }
        void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or System.Xml.XmlException or System.Security.SecurityException) { log($"תוכנות מותקנות, {what}: {e.Message}"); }
        }

        // רכיבי COM של קיצורי הדרך דורשים STA
        var t = new Thread(() =>
        {
            Try("תפריט התחל", () => Shortcuts(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), 0, Add));
            Try("שולחן העבודה", () => Shortcuts(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), 0, Add));
            Try("משתמשים", () => { foreach (var dir in Profiles()) { Shortcuts(Path.Combine(dir, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs"), 2, Add); Shortcuts(Path.Combine(dir, "Desktop"), 2, Add); } });
        });
        t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
        Try("החנות", () => Store(Add));
        foreach (var root in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths" }) Try("רישום", () => AppPaths(root, Add));
        return found.ToDictionary(x => x.Key, x => x.Value.Name, StringComparer.OrdinalIgnoreCase);
    }

    static IEnumerable<string> Profiles()
    {
        using var list = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")!;
        foreach (var sid in list.GetSubKeyNames().Where(n => n.StartsWith("S-1-5-21-")))
            using (var p = list.OpenSubKey(sid)) if (p?.GetValue("ProfileImagePath") is string d) yield return d;
    }

    static void Shortcuts(string dir, int rank, Action<string?, string?, int> add)
    {
        if (!Directory.Exists(dir)) return;
        var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in Directory.EnumerateFiles(dir, "*.lnk", opt).Take(2000))
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(f, 0);
                var path = new StringBuilder(1024); var args = new StringBuilder(1024);
                if (link.GetPath(path, path.Capacity, IntPtr.Zero, 4) < 0) continue;     // 4 = הנתיב כמו שנכתב, בלי לחפש
                _ = link.GetArguments(args, args.Capacity);
                // דיסקורד ודומותיו נפתחות דרך Update.exe
                var real = Squirrel().Match(args.ToString()) is { Success: true } m ? m.Groups[1].Value : path.ToString();
                add(real, Path.GetFileNameWithoutExtension(f), rank + (args.Length > 0 ? 1 : 0));
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException) { }   // קיצור פגום
            finally { Marshal.FinalReleaseComObject(link); }
        }
    }

    /// <summary>אפליקציות מהחנות של Microsoft, כמו מחשבון, Minecraft ו-WhatsApp.</summary>
    static void Store(Action<string?, string?, int> add)
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        if (!Directory.Exists(root)) return;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var file = Path.Combine(dir, "AppxManifest.xml");
            try
            {
                if (!File.Exists(file)) continue;
                var x = XDocument.Load(file).Root!;
                static string? At(XElement e, string n) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == n)?.Value;
                var id = At(x.Elements().First(e => e.Name.LocalName == "Identity"), "Name") ?? "";
                foreach (var app in x.Descendants().Where(e => e.Name.LocalName == "Application"))
                {
                    var look = app.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
                    if (look is null || At(look, "AppListEntry") == "none") continue;
                    var name = Resolve(At(look, "DisplayName") ?? "", dir, id); var exe = At(app, "Executable");
                    if (Path.GetFileName(exe ?? "").Equals("GameLaunchHelper.exe", StringComparison.OrdinalIgnoreCase) && Path.Combine(dir, "MicrosoftGame.config") is var g && File.Exists(g))
                        foreach (var e in XDocument.Load(g).Descendants().Where(e => e.Name.LocalName == "Executable")) add(At(e, "Name"), name, 4);
                    else add(exe, name, 4);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidOperationException) { }
        }
    }

    static string Resolve(string name, string dir, string id)
    {
        if (!name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return name;
        var key = name[12..]; var plain = id[(id.LastIndexOf('.') + 1)..];
        var uri = key.StartsWith("//") && !key.StartsWith("///") ? name : $"ms-resource://{id}/{(key.TrimStart('/') is var k && k.Contains('/') ? k : "Resources/" + k)}";
        var res = new StringBuilder(256);
        return SHLoadIndirectString($"@{{{Path.Combine(dir, "resources.pri")}?{uri}}}", res, res.Capacity, IntPtr.Zero) == 0 && res.Length > 0 ? res.ToString() : plain;
    }

    /// <summary>רשימה ש-Windows מחזיק, למשל ל-Office. השם נלקח מתוך הקובץ. רק מנהלים כותבים לכאן.</summary>
    static void AppPaths(string root, Action<string?, string?, int> add)
    {
        using var k = Registry.LocalMachine.OpenSubKey(root); if (k is null) return;
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var n in k.GetSubKeyNames())
        {
            using var e = k.OpenSubKey(n);
            if ((e?.GetValue(null) as string)?.Trim('"') is { Length: > 0 } path && !path.StartsWith(win, StringComparison.OrdinalIgnoreCase) && File.Exists(path)) add(path, FileVersionInfo.GetVersionInfo(path).FileDescription, 6);
        }
    }

    [DllImport("shlwapi", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string src, StringBuilder dst, int size, IntPtr reserved);
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink;
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr id); void SetIDList(IntPtr id);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int size);
    }
}
