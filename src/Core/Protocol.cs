namespace FamilyGuard.Core;

/// <summary>הודעות בין המסך לשירות, שורה אחת של JSON לכל הודעה.</summary>
public class Request
{
    public string Cmd { get; set; } = "";
    public string? Password { get; set; }
    public string? NewPassword { get; set; }
    public string? UserId { get; set; }
    public GrantKind Kind { get; set; }
    public string? Value { get; set; }
    public string? Text { get; set; }
    public int Minutes { get; set; }
    public bool On { get; set; }
    public UserPolicy? User { get; set; }
    public List<int>? Warn { get; set; }
}

public class Response
{
    public bool Ok { get; set; } = true;
    public string? Error { get; set; }
    public string? Text { get; set; }
    public Status? Status { get; set; }
    public ParentView? Parent { get; set; }
    /// <summary>הסיסמה נכונה, אבל אסור להיכנס עכשיו (זמן או נעילה). המסך מציע לבקש עוד זמן.</summary>
    public bool Denied { get; set; }
    /// <summary>נגמר הזמן במסך הכניסה: פרסים שהילד יכול להשתמש בהם כדי להיכנס.</summary>
    public List<RewardInfo> Rewards { get; set; } = new();
    public static Response Fail(string e) => new() { Ok = false, Error = e };
}

public class Status
{
    public bool NeedsSetup { get; set; }
    /// <summary>המשתמש המחובר הוא מנהל Windows (רק הוא רשאי לבצע הגדרה ראשונה).</summary>
    public bool IsAdmin { get; set; }
    public string DisplayName { get; set; } = "";
    public string Theme { get; set; } = "clean";
    public bool Managed { get; set; }
    public int? MinutesLeft { get; set; }
    public double UsedToday { get; set; }
    public bool Paused { get; set; }
    /// <summary>הזמן נגמר והילד נשאר מחובר. מה מותר עכשיו, במילים. null = לא במצב הזה.</summary>
    public string? Limited { get; set; }
    public bool Internet { get; set; } = true;
    /// <summary>האינטרנט חסום, חוץ מאתרים שההורים אישרו עכשיו.</summary>
    public bool SitesOnly { get; set; }
    /// <summary>אתרים שנחסמו ממש עכשיו, מהאחרון לראשון.</summary>
    public List<BlockedSite> BlockedSites { get; set; } = new();
    /// <summary>הסתרת תמונות: מה המסך צריך להפעיל עכשיו. HidesImages: מוגדר לילד, גם אם פתוח לרגע.</summary>
    public ImageLevel Images { get; set; }
    public bool HidesImages { get; set; }
    /// <summary>מצב שיעורי בית, במילים. null = כבוי.</summary>
    public string? Homework { get; set; }
    /// <summary>אף אחד לא נכנס: מציגים את מסך הכניסה מעל הכול.</summary>
    public bool NeedsLogin { get; set; }
    /// <summary>למה חזרנו למסך הכניסה, למשל "הזמן היומי נגמר".</summary>
    public string? LoginMessage { get; set; }
    public List<LoginUser> LoginUsers { get; set; } = new();
    /// <summary>הילד בחר בעצמו בשיעורי בית, ויכול גם לחזור. HomeworkOffer: יכול לעבור לשיעורי בית.</summary>
    public bool HomeworkChosen { get; set; }
    public bool HomeworkOffer { get; set; }
    public bool RequestPending { get; set; }
    public List<TaskInfo> Tasks { get; set; } = new();
    public List<RewardInfo> Rewards { get; set; } = new();
    public List<int> WarnMinutes { get; set; } = new();
    /// <summary>הודעות חד-פעמיות להצגה, למשל "התוכנה חסומה".</summary>
    public List<string> Notices { get; set; } = new();
}

public class ParentView
{
    public List<UserPolicy> Users { get; set; } = new();
    public List<int> WarnMinutes { get; set; } = new();
    public FamilyState State { get; set; } = new();
    public bool SignOutOnAway { get; set; }
    public string City { get; set; } = "";
    public List<NetworkMark> Networks { get; set; } = new();
    public NetworkInfo? Network { get; set; }
    public string? SiteProblem { get; set; }
    public string? ImageProblem { get; set; }
    /// <summary>משתמשים שכבר יש להם סיסמה.</summary>
    public List<string> WithPassword { get; set; } = new();
    /// <summary>חשבון ה-Windows הנוכחי הוא מנהל: ילד שמשתמש בו יכול לעקוף את התוכנה.</summary>
    public bool WindowsIsAdmin { get; set; }
    public CloudInfo? Cloud { get; set; }
}

/// <param name="State">ריק = אפשר לסמן, pending = ממתינה להורים, done = אושרה היום</param>
public record TaskInfo(string Id, string Name, int Minutes, string State);
public record RewardInfo(string Id, string Text, int Minutes);
public record BlockedSite(string Site, string Reason);
public record LoginUser(string Id, string Name, bool NeedsPassword, bool Homework = false);
