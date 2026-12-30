using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;
using FamilyGuard.Core;
namespace FamilyGuard.Service;

class WindowsPlatform(Action<string> log) : IPlatform
{
    const string AllRules = "FamilyGuard-", RulePrefix = "FamilyGuard-NoInternet-", DnsPrefix = "FamilyGuard-Dns-";
    static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
    static readonly string[] SystemDirs = ["System32\\", "SysWOW64\\", "SystemApps\\", "ImmersiveControlPanel\\", "WinSxS\\"];
    // האנטי-וירוס של Windows
    static readonly string[] Defender = [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender") + "\\",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender") + "\\"];
    /// <summary>תהליכים ש-Windows מגן עליהם ואי אפשר לסגור: לא מנסים שוב ושוב.</summary>
    readonly ConcurrentDictionary<(int Pid, string Path), bool> _protected = new();
    readonly ConcurrentDictionary<string, (string? Name, string? Title)> _original = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Session> ActiveSessions() =>
        Native.ActiveSessionIds().Select(id => (id, user: Native.SessionUser(id))).Where(x => x.user != "")
            // לא ניתן לבדוק? מתייחסים כמנהל, כדי לא לנעול הורה בטעות
            .Select(x => new Session(x.id, x.user, Native.IsAdmin(x.user) ?? true, Native.SessionLocked(x.id))).ToList();

    public IReadOnlyList<Proc> Processes(int session)
    {
        var list = new List<Proc>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try
                {
                    if (p.SessionId != session) continue;
                    var path = Native.ProcessPath(p.Id);
                    if (path is null) { list.Add(new(p.Id, p.ProcessName + ".exe", null, true)); continue; }
                    bool system = IsSystem(path) || _protected.ContainsKey((p.Id, path));
                    var (name, title) = system ? default : _original.GetOrAdd(path, Original);
                    list.Add(new(p.Id, Path.GetFileName(path), name, system, title));
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }  // נסגר בינתיים
            }
        return list;
    }

    static bool IsSystem(string path)
    {
        if (path.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase)) return true;
        if (Defender.Any(d => path.StartsWith(d, StringComparison.OrdinalIgnoreCase))) return true;
        if (!path.StartsWith(Win, StringComparison.OrdinalIgnoreCase)) return false;
        var rest = path[Win.Length..];
        return !rest.Contains('\\') || SystemDirs.Any(d => rest.StartsWith(d, StringComparison.OrdinalIgnoreCase));
    }

    static (string?, string?) Original(string path)
    {
        try { var v = FileVersionInfo.GetVersionInfo(path); return (v.OriginalFilename, string.IsNullOrWhiteSpace(v.FileDescription) ? v.ProductName : v.FileDescription); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return default; }
    }

    public void Kill(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.Kill(); }
        catch (ArgumentException) { }               // כבר נסגר
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 5)
        {
            if (Native.ProcessPath(pid) is { } path && _protected.TryAdd((pid, path), true)) log($"Windows מגן על {path}, ולכן הוא לא נסגר");
        }
    }

    public void Disconnect(int session)
    {
        if (!Native.WTSDisconnectSession(IntPtr.Zero, session, false)) throw new System.ComponentModel.Win32Exception();
    }

    public void ShowMessage(int session, string text)
    {
        const string title = "Family Guard";
        // MB_ICONINFORMATION | MB_RTLREADING | MB_RIGHT | MB_TOPMOST
        Native.WTSSendMessage(IntPtr.Zero, session, title, title.Length * 2, text, text.Length * 2, 0x40 | 0x100000 | 0x80000 | 0x40000, 30, out _, false);
    }

    /// <summary>כלל בחומת האש של Windows שחל רק על המשתמש הזה. נשאר גם אם השירות נעצר.</summary>
    public void SetInternetBlocked(string windowsUser, bool blocked)
    {
        if (Sid(windowsUser) is not { } sid) return;
        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
        var name = RulePrefix + sid;
        policy.Rules.Remove(name);                  // לא זורק שגיאה אם הכלל לא קיים
        if (blocked) policy.Rules.Add(BlockRule(name, windowsUser, sid));
    }

    string? Sid(string windowsUser)
    {
        try { return new NTAccount(Environment.MachineName, windowsUser).Translate(typeof(SecurityIdentifier)).Value; }
        catch (IdentityNotMappedException) { log($"החשבון {windowsUser} לא קיים"); return null; }
    }

    static dynamic BlockRule(string name, string windowsUser, string sid)
    {
        dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true)!)!;
        rule.Name = name;
        rule.Description = "Family Guard: " + windowsUser;
        rule.Direction = 2;                         // יוצא
        rule.Action = 0;                            // חסימה
        rule.Profiles = int.MaxValue;               // כל סוגי הרשתות
        rule.LocalUserAuthorizedList = $"D:(A;;CC;;;{sid})";
        rule.Enabled = true;
        return rule;
    }

    // שרתי DNS ציבוריים, שדרכם אפשר לשאול כתובות בלי לעבור בסינון
    const string PublicDns = "1.1.1.1,1.0.0.1,1.1.1.2,1.1.1.3,8.8.8.8,8.8.4.4,9.9.9.9,149.112.112.112,208.67.222.222,208.67.220.220,94.140.14.14,94.140.15.15,2606:4700:4700::1111,2606:4700:4700::1001,2001:4860:4860::8888,2001:4860:4860::8844,2620:fe::fe";
    readonly SiteGuard _sites = new(log);
    public Task WatchNetwork(CancellationToken stop) => _sites.Watch(stop);
    public string? SiteProblem => _sites.Problem;
    public IReadOnlyList<SiteHit> TakeSites() => _sites.Take();
    public NetworkInfo? Network => _sites.Network;

    /// <summary>הסינון עצמו, וחסימה לתוכנות של הילד לשאול שרתי DNS אחרים. Windows עצמו ממשיך לשאול דרך הסינון.</summary>
    public void SetSites(string windowsUser, SiteRules? rules)
    {
        _sites.Set(windowsUser, rules);
        if (Sid(windowsUser) is not { } sid) return;
        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
        foreach (var part in new[] { "Udp-", "Tcp-", "Public-" }) policy.Rules.Remove(DnsPrefix + part + sid);
        if (rules is null) return;
        foreach (var (part, protocol) in new[] { ("Udp-", 17), ("Tcp-", 6), ("Public-", 256) })
        {
            dynamic r = BlockRule(DnsPrefix + part + sid, windowsUser, sid);
            r.Protocol = protocol;
            if (protocol == 256) r.RemoteAddresses = PublicDns; else r.RemotePorts = "53,853";
            policy.Rules.Add(r);
        }
    }

    static void RemoveAllRules()
    {
        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
        var names = new List<string>();
        foreach (dynamic r in policy.Rules) if (r.Name is string n && n.StartsWith(AllRules)) names.Add(n);
        foreach (var n in names) policy.Rules.Remove(n);
    }

    const string PolicyKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\System", Mark = "FamilyGuard";

    public void SetTaskManagerBlocked(string windowsUser, bool blocked)
    {
        var sid = new NTAccount(Environment.MachineName, windowsUser).Translate(typeof(SecurityIdentifier)).Value;
        using var hive = Registry.Users.OpenSubKey(sid, true);
        if (hive is not null) TaskManager(hive, blocked);
    }

    static void TaskManager(RegistryKey hive, bool blocked)
    {
        using var k = blocked ? hive.CreateSubKey(PolicyKey) : hive.OpenSubKey(PolicyKey, true);
        if (blocked) { k!.SetValue("DisableTaskMgr", 1); k.SetValue(Mark, 1); }
        else if (k?.GetValue(Mark) is not null) { k.DeleteValue("DisableTaskMgr", false); k.DeleteValue(Mark, false); }   // רק מה שאנחנו שינינו
    }

    /// <summary>מבטל כל שינוי שעשינו ב-Windows. בהסרת התוכנה גם אצל חשבונות שלא מחוברים עכשיו.</summary>
    public static void UndoAll(bool offlineToo)
    {
        RemoveAllRules();
        SiteGuard.UndoAll();
        foreach (var sid in Registry.Users.GetSubKeyNames().Where(n => n.StartsWith("S-1-5-21-") && !n.EndsWith("_Classes")))
            using (var hive = Registry.Users.OpenSubKey(sid, true)) if (hive is not null) TaskManager(hive, false);
        if (!offlineToo) return;
        using var profiles = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")!;
        foreach (var sid in profiles.GetSubKeyNames().Where(n => n.StartsWith("S-1-5-21-") && !Registry.Users.GetSubKeyNames().Contains(n)))
        {
            using var p = profiles.OpenSubKey(sid);
            if (p?.GetValue("ProfileImagePath") is not string dir || !File.Exists(Path.Combine(dir, "NTUSER.DAT"))) continue;
            const string tmp = "FamilyGuardTmp";
            if (Reg("load", $"HKU\\{tmp}", Path.Combine(dir, "NTUSER.DAT")) != 0) continue;
            using (var hive = Registry.Users.OpenSubKey(tmp, true)) if (hive is not null) TaskManager(hive, false);
            GC.Collect(); GC.WaitForPendingFinalizers();
            Reg("unload", $"HKU\\{tmp}");
        }
    }

    static int Reg(params string[] args)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"), args) { CreateNoWindow = true, UseShellExecute = false })!;
        p.WaitForExit(); return p.ExitCode;
    }

    public void StartUi(int session) => Native.StartInSession(session, Path.Combine(AppContext.BaseDirectory, "FamilyGuard.App.exe"), "--tray");
    public void CreateFamilyAccount(string name) => Native.CreateAccount(name);
}
