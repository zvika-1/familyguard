namespace FamilyGuard.Core;

public record Session(int Id, string User, bool IsAdmin, bool Locked);
/// <param name="System">קובץ של Windows עצמו, או של Family Guard.</param>
/// <param name="Title">שם התוכנה כפי שהיצרן רשם בקובץ.</param>
public record Proc(int Pid, string Exe, string? OriginalName, bool System, string? Title = null);

/// <summary>כל מה שהתוכנה עושה במערכת ההפעלה. ב-Windows המימוש ב-Service; בבדיקות יש מימוש מדומה.</summary>
public interface IPlatform
{
    IReadOnlyList<Session> ActiveSessions();
    IReadOnlyList<Proc> Processes(int session);
    void Kill(int pid);
    /// <summary>מחזיר את המחשב למסך הכניסה. התוכנות והקבצים של הילד נשארים פתוחים.</summary>
    void Disconnect(int session);
    void ShowMessage(int session, string text);
    void SetInternetBlocked(string windowsUser, bool blocked);
    /// <summary>מפעיל את סינון האתרים למי שמחובר בחשבון הזה. null = בלי סינון.</summary>
    void SetSites(string windowsUser, SiteRules? rules);
    /// <summary>למה הסינון לא פועל, או null אם הכול תקין.</summary>
    string? SiteProblem { get; }
    /// <summary>אתרים שנפתחו או נחסמו מאז הקריאה הקודמת.</summary>
    IReadOnlyList<SiteHit> TakeSites();
    /// <summary>הרשת שהמחשב מחובר אליה עכשיו.</summary>
    NetworkInfo? Network { get; }
    /// <summary>מנהל המשימות נעול כשילד מחובר או כשאף אחד לא מחובר, כדי שלא יסגרו את מסך הכניסה.</summary>
    void SetTaskManagerBlocked(string windowsUser, bool blocked);
    /// <summary>מפעיל את המסך של Family Guard אצל המשתמש, אם הוא נסגר.</summary>
    void StartUi(int session);
    /// <summary>יוצר חשבון Windows רגיל (לא מנהל), בלי סיסמה, לשימוש כל המשפחה.</summary>
    void CreateFamilyAccount(string name);
}
