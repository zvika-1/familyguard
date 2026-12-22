using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using FamilyGuard.Core;
namespace FamilyGuard.Service;

/// <summary>קריאות ל-Windows: התחברויות פעילות וחשבונות מקומיים.</summary>
static class Native
{
    // ---------- התחברויות ----------
    [StructLayout(LayoutKind.Sequential)]
    struct WTS_SESSION_INFO { public int SessionId; public IntPtr Name; public int State; }

    [DllImport("wtsapi32", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSEnumerateSessionsW")]
    static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);
    [DllImport("wtsapi32", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSQuerySessionInformationW")]
    static extern bool WTSQuerySessionInformation(IntPtr server, int session, int cls, out IntPtr buf, out int bytes);
    [DllImport("wtsapi32")] static extern void WTSFreeMemory(IntPtr p);
    [DllImport("wtsapi32", SetLastError = true)] public static extern bool WTSDisconnectSession(IntPtr server, int session, bool wait);
    [DllImport("wtsapi32", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "WTSSendMessageW")]
    public static extern bool WTSSendMessage(IntPtr server, int session, string title, int titleBytes, string msg, int msgBytes, int style, int timeout, out int response, bool wait);
    [DllImport("kernel32", SetLastError = true)]
    public static extern bool GetNamedPipeClientSessionId(SafeHandle pipe, out int session);

    const int Active = 0, WTSUserName = 5, WTSSessionInfoEx = 25;

    public static List<int> ActiveSessionIds()
    {
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var p, out var n)) throw new Win32Exception();
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            return Enumerable.Range(0, n).Select(i => Marshal.PtrToStructure<WTS_SESSION_INFO>(p + i * size))
                .Where(s => s.State == Active).Select(s => s.SessionId).ToList();
        }
        finally { WTSFreeMemory(p); }
    }

    public static string SessionUser(int session)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, WTSUserName, out var p, out _)) return "";
        try { return Marshal.PtrToStringUni(p) ?? ""; } finally { WTSFreeMemory(p); }
    }

    public static bool SessionLocked(int session)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, WTSSessionInfoEx, out var p, out _)) return false;
        // Level(4) + יישור(4) + SessionId(4) + State(4) + Flags(4). Flags: 0=נעול, 1=פתוח
        try { return Marshal.ReadInt32(p) == 1 && Marshal.ReadInt32(p, 16) == 0; } finally { WTSFreeMemory(p); }
    }

    // ---------- קבצי תהליכים ----------
    [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);

    public static string? ProcessPath(int pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    // ---------- הפעלת המסך אצל המשתמש ----------
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb; public string? reserved; public string? desktop; public string? title;
        public int x, y, w, h, cw, ch, fill, flags; public short show, cb2; public IntPtr r2, stdin, stdout, stderr;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr process, thread; public int pid, tid; }
    [DllImport("wtsapi32", SetLastError = true)] static extern bool WTSQueryUserToken(int session, out IntPtr token);
    [DllImport("userenv", SetLastError = true)] static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
    [DllImport("userenv")] static extern bool DestroyEnvironmentBlock(IntPtr env);
    [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessAsUserW")]
    static extern bool CreateProcessAsUser(IntPtr token, string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

    /// <summary>רץ בהרשאות של המשתמש עצמו, לא של השירות.</summary>
    public static void StartInSession(int session, string exe, string args)
    {
        if (!WTSQueryUserToken(session, out var token)) throw new Win32Exception();
        IntPtr env = IntPtr.Zero;
        try
        {
            if (!CreateEnvironmentBlock(out env, token, false)) throw new Win32Exception();
            var si = new STARTUPINFO { desktop = "winsta0\\default" };
            si.cb = Marshal.SizeOf<STARTUPINFO>();
            const int unicodeEnv = 0x400;
            if (!CreateProcessAsUser(token, exe, new StringBuilder($"\"{exe}\" {args}"), IntPtr.Zero, IntPtr.Zero, false, unicodeEnv, env, Path.GetDirectoryName(exe), ref si, out var pi)) throw new Win32Exception();
            CloseHandle(pi.thread); CloseHandle(pi.process);
        }
        finally { if (env != IntPtr.Zero) DestroyEnvironmentBlock(env); CloseHandle(token); }
    }

    // ---------- שינה ומסך כבוי ----------
    [DllImport("api-ms-win-core-realtime-l1-1-1")] static extern void QueryInterruptTime(out ulong t);
    [DllImport("kernel32")] static extern bool QueryUnbiasedInterruptTime(out ulong t);

    /// <summary>כמה זמן המחשב ישן בסך הכול מאז שהופעל. גדל רק בזמן שינה.</summary>
    public static TimeSpan TimeAsleep()
    {
        QueryUnbiasedInterruptTime(out var awake); QueryInterruptTime(out var all);
        return TimeSpan.FromTicks((long)(all - awake));
    }

    delegate int PowerCallback(IntPtr ctx, int type, IntPtr setting);
    [StructLayout(LayoutKind.Sequential)] struct SUBSCRIBE { public PowerCallback callback; public IntPtr context; }
    [DllImport("powrprof")] static extern int PowerSettingRegisterNotification(ref Guid setting, int flags, ref SUBSCRIBE s, out IntPtr handle);
    static PowerCallback? _keep;

    public static void WatchDisplay(Action<bool> changed)
    {
        var id = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");       // GUID_CONSOLE_DISPLAY_STATE
        _keep = (_, type, p) =>
        {
            if (type == 0x8013) changed(Marshal.ReadInt32(p, 20) != 0);   // 0=כבוי, 1=דלוק, 2=מעומעם
            return 0;
        };
        var s = new SUBSCRIBE { callback = _keep };
        int rc = PowerSettingRegisterNotification(ref id, 2, ref s, out _);
        if (rc != 0) throw new Win32Exception(rc);
    }

    // ---------- חשבונות מקומיים ----------
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct USER_INFO_1
    {
        public string name; public string? password; public int age; public int priv;
        public string? home; public string? comment; public int flags; public string? script;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct LOCALGROUP_MEMBERS_INFO_3 { public string name; }

    [DllImport("netapi32", CharSet = CharSet.Unicode)] static extern int NetUserAdd(string? server, int level, ref USER_INFO_1 u, out int parm);
    [DllImport("netapi32", CharSet = CharSet.Unicode)] static extern int NetUserDel(string? server, string name);
    [DllImport("netapi32", CharSet = CharSet.Unicode)] static extern int NetLocalGroupAddMembers(string? server, string group, int level, ref LOCALGROUP_MEMBERS_INFO_3 m, int count);
    [DllImport("netapi32", CharSet = CharSet.Unicode)] static extern int NetUserGetLocalGroups(string? server, string user, int level, int flags, out IntPtr buf, int max, out int read, out int total);
    [DllImport("netapi32")] static extern int NetApiBufferFree(IntPtr p);

    static string GroupName(WellKnownSidType t) =>
        ((NTAccount)new SecurityIdentifier(t, null).Translate(typeof(NTAccount))).Value.Split('\\').Last();
    static readonly Lazy<string> Admins = new(() => GroupName(WellKnownSidType.BuiltinAdministratorsSid));

    /// <summary>null = לא ניתן לבדוק (למשל חשבון של ארגון).</summary>
    public static bool? IsAdmin(string user)
    {
        // דגל 1 = כולל חברות עקיפה בקבוצה
        if (NetUserGetLocalGroups(null, user, 0, 1, out var p, -1, out var n, out _) != 0) return null;
        try
        {
            return Enumerable.Range(0, n).Any(i =>
                string.Equals(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * IntPtr.Size)), Admins.Value, StringComparison.OrdinalIgnoreCase));
        }
        finally { NetApiBufferFree(p); }
    }

    public static void CreateAccount(string name)
    {
        // בלי סיסמה: הכניסה האמיתית היא במסך של Family Guard. סקריפט(1), סיסמה לא חובה(0x20), אי אפשר לקבוע אחת(0x40), בלי תפוגה(0x10000)
        var u = new USER_INFO_1 { name = name, password = null, priv = 1, flags = 0x10061, comment = "Family Guard" };
        Check(NetUserAdd(null, 1, ref u, out _));
        var m = new LOCALGROUP_MEMBERS_INFO_3 { name = Environment.MachineName + "\\" + name };
        int rc = NetLocalGroupAddMembers(null, GroupName(WellKnownSidType.BuiltinUsersSid), 3, ref m, 1);
        if (rc is not (0 or 1378)) { NetUserDel(null, name); Check(rc); }
    }

    static void Check(int rc)
    {
        if (rc == 0) return;
        throw rc switch
        {
            2224 => new UserError("כבר קיים חשבון בשם הזה"),
            2202 => new UserError("Windows לא מקבל את השם הזה"),
            2245 or 1325 => new UserError("המחשב הזה לא מרשה חשבון Windows בלי סיסמה"),
            _ => new Win32Exception(rc)
        };
    }
}
