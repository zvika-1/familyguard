namespace FamilyGuard.Core;

public enum Role { Child, Guest, Parent }
public enum GrantKind { Time, App, Internet, Site, Images }
/// <summary>הסתרת תמונות על המסך: בלי, עירום, גם לבוש חושף, או גם לבוש צמוד.</summary>
public enum ImageLevel { Off, Nudity, Modest, Strict }
/// <summary>כשנגמר הזמן: חוזרים למסך הכניסה, או נשארים מחוברים עם הגבלות.</summary>
public enum TimeUp { Lock, Limit }
/// <summary>אילו תוכנות נפתחות אחרי שנגמר הזמן: כולן, רק הרשימה (לבנה), או כולן חוץ מהרשימה (שחורה).</summary>
public enum TimeUpApps { All, Only, Except }

/// <summary>טווח שעות באותו יום, בדקות מחצות. End=1440 פירושו עד חצות.</summary>
public record TimeRange(int Start, int End)
{
    public bool Contains(int minute) => minute >= Start && minute < End;
}

public class AppRule
{
    public string Exe { get; set; } = "";
    /// <summary>null = חסום לגמרי. מספר = מותר עד כמות הדקות הזו ביום.</summary>
    public int? DailyMinutes { get; set; }
}

/// <summary>משימה שההורים הגדירו. אחרי אישור הילד מקבל עליה דקות.</summary>
public class Chore
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public int Minutes { get; set; } = 15;
    /// <summary>true = פעם אחת, ואחרי האישור היא נמחקת. false = אפשר בכל יום.</summary>
    public bool Once { get; set; }
}

/// <summary>דקות שהילד הרוויח. הוא בוחר מתי להשתמש, ואז הן נוספות למכסה של אותו יום ואותו שבוע.</summary>
public class Reward
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string Text { get; set; } = "";
    public int Minutes { get; set; }
    /// <summary>היום שבו המשימה נעשתה, והיום שבו השתמשו בפרס. ריק = עוד לא השתמשו.</summary>
    public string Day { get; set; } = "";
    public string UsedDay { get; set; } = "";
}

/// <summary>הגדרות של משתמש אחד. ימים: 0=ראשון ... 6=שבת.</summary>
public class UserPolicy
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = "";
    public Role Role { get; set; } = Role.Child;
    public bool Enabled { get; set; } = true;
    public string Theme { get; set; } = "clean";

    /// <summary>יום שאינו מופיע = מותר כל היום. רשימה ריקה = אסור כל היום.</summary>
    public Dictionary<int, List<TimeRange>> Hours { get; set; } = new();
    /// <summary>יום שאינו מופיע = בלי מכסה יומית.</summary>
    public Dictionary<int, int> DailyMinutes { get; set; } = new();
    public int? WeeklyMinutes { get; set; }
    /// <summary>חג לפי ההגדרות של שבת, וערב חג לפי ההגדרות של שישי.</summary>
    public bool HolidaysLikeShabbat { get; set; } = true;
    /// <summary>ביום שישי השימוש נגמר כך וכך דקות לפני כניסת שבת. null = לא לפי שבת.</summary>
    public int? ShabbatBefore { get; set; }
    /// <summary>במוצאי שבת השימוש מתחיל כך וכך דקות אחרי צאת שבת, ועד אז סגור. null = לא לפי שבת.</summary>
    public int? ShabbatAfter { get; set; }

    public TimeUp TimeUp { get; set; } = TimeUp.Lock;
    public bool TimeUpNoInternet { get; set; } = true;
    public TimeUpApps TimeUpApps { get; set; } = TimeUpApps.All;
    public List<string> TimeUpList { get; set; } = new();

    public bool InternetEnabled { get; set; } = true;
    /// <summary>סינון אתרים. Off = לא נוגעים באינטרנט וגם לא רושמים אתרים.</summary>
    public SiteMode Sites { get; set; }
    public List<string> BlockedTopics { get; set; } = new();
    public List<string> BlockedSites { get; set; } = new();
    public List<string> AllowedSites { get; set; } = new();
    public bool SafeSearch { get; set; } = true;
    public bool SafeYoutube { get; set; } = true;
    /// <summary>ההגדרה שמוצעת למשתמש חדש.</summary>
    public UserPolicy WithSites() { (Sites, BlockedTopics, Images) = (SiteMode.Filter, [.. Topics.Default], ImageLevel.Modest); return this; }
    /// <summary>הסתרת תמונות על המסך, בכל תוכנה ובכל דפדפן.</summary>
    public ImageLevel Images { get; set; }
    public List<AppRule> Apps { get; set; } = new();

    public List<Chore> Tasks { get; set; } = new();

    /// <summary>מצב שיעורי בית: רק התוכנות שברשימה מותרות.</summary>
    public bool HomeworkMode { get; set; }
    public List<string> HomeworkApps { get; set; } = new();
    public bool HomeworkNoInternet { get; set; }
    /// <summary>false = הזמן לא נספר, והמכסה היומית והשבועית לא עוצרות. שעות הפעילות נשארות.</summary>
    public bool HomeworkCounts { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore] public bool FreeHomework => HomeworkMode && !HomeworkCounts;
    /// <summary>הילד יכול לבחור בעצמו להיכנס לשיעורי בית: ההורים קבעו לזה תוכנות, והמצב לא דלוק ממילא.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool CanChooseHomework => Role != Role.Parent && Enabled && !HomeworkMode && HomeworkApps.Count > 0;
    /// <summary>אותן הגדרות, במצב שיעורי בית. לקריאה בלבד.</summary>
    public UserPolicy InHomework() { var p = (UserPolicy)MemberwiseClone(); p.HomeworkMode = true; return p; }
}

public class FamilyConfig
{
    public string? ParentHash { get; set; }
    public string? RecoveryHash { get; set; }
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public List<int> WarnMinutes { get; set; } = new() { 5, 1 };
    public int RetentionDays { get; set; } = 60;
    public List<UserPolicy> Users { get; set; } = new();
    /// <summary>מזהה משתמש ← גיבוב סיסמה. נפרד מההגדרות, כדי שלא יישלח למסך.</summary>
    public Dictionary<string, string> UserHashes { get; set; } = new();
    /// <summary>אחרי שינה, מסך כבוי או נעילה: true = חוזרים למסך הכניסה, false = ממשיכים עם המשתמש האחרון.</summary>
    public bool SignOutOnAway { get; set; } = true;
    /// <summary>לפי איזו עיר מחשבים כניסת שבת וצאת שבת.</summary>
    public string City { get; set; } = Shabbat.DefaultCity;
    /// <summary>רשתות שיש בהן כבר סינון, כמו נטפרי או רימון.</summary>
    public List<NetworkMark> Networks { get; set; } = new();
}

public class Grant
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = "";
    public GrantKind Kind { get; set; }
    public string Value { get; set; } = "";
    public DateTimeOffset Until { get; set; }
}

/// <summary>השהיה (הכול פתוח) או נעילה יזומה. UserId="*" = כולם.</summary>
public class Override
{
    public string UserId { get; set; } = "*";
    public DateTimeOffset Until { get; set; }
}

public class TimeRequest
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = "";
    public string UserName { get; set; } = "";
    public GrantKind Kind { get; set; }
    public string Value { get; set; } = "";
    public string Reason { get; set; } = "";
    /// <summary>הקישור המלא שהילד שלח, כדי שההורים יוכלו לבדוק.</summary>
    public string Link { get; set; } = "";
    /// <summary>כמה דקות הילד ביקש. 0 = לא ציין.</summary>
    public int Minutes { get; set; }
    /// <summary>המשימה שהילד סיים. ריק = בקשה רגילה.</summary>
    public string Task { get; set; } = "";
    public DateTimeOffset At { get; set; }
}

public class AuditEntry
{
    public DateTimeOffset At { get; set; }
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>דבר שכדאי להורים לדעת עליו, ולא רק רישום ביומן.</summary>
    public bool Alert { get; set; }
}

public class DayUsage
{
    public double Minutes { get; set; }
    /// <summary>שיעורי בית שלא נספרו בזמן השימוש.</summary>
    public double Homework { get; set; }
    public Dictionary<string, double> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>אתרים שנפתחו ← כמה פעמים. אתרים שנחסמו ← למה.</summary>
    public Dictionary<string, int> Sites { get; set; } = new();
    public Dictionary<string, string> Blocked { get; set; } = new();
    /// <summary>כמה תמונות הוסתרו. התמונות עצמן לא נשמרות.</summary>
    public int Images { get; set; }
    /// <summary>בלי האתרים: מה שכל המחשבים והטלפונים מקבלים בכל דקה. האתרים נשמרים רק בהיסטוריה.</summary>
    public DayUsage WithoutSites() => new() { Minutes = Minutes, Homework = Homework, Apps = Apps, Images = Images };
    public static DayUsage Sum(DayUsage a, DayUsage b)
    {
        var r = new DayUsage { Minutes = a.Minutes + b.Minutes, Homework = a.Homework + b.Homework, Images = a.Images + b.Images };
        foreach (var x in a.Apps.Concat(b.Apps)) r.Apps[x.Key] = r.Apps.GetValueOrDefault(x.Key) + x.Value;
        foreach (var x in a.Sites.Concat(b.Sites)) r.Sites[x.Key] = r.Sites.GetValueOrDefault(x.Key) + x.Value;
        foreach (var x in a.Blocked.Concat(b.Blocked)) r.Blocked[x.Key] = x.Value;
        return r;
    }
}

public class FamilyState
{
    /// <summary>מזהה משתמש ← תאריך yyyy-MM-dd ← שימוש.</summary>
    public Dictionary<string, Dictionary<string, DayUsage>> Usage { get; set; } = new();
    /// <summary>אותו מבנה, מהמחשבים האחרים של המשפחה. נספר במכסה, ולא נשלח מכאן שוב.</summary>
    public Dictionary<string, Dictionary<string, DayUsage>> OtherUsage { get; set; } = new();
    public void AddOther(string user, string day, DayUsage u)
    {
        if (!OtherUsage.TryGetValue(user, out var days)) OtherUsage[user] = days = new();
        days[day] = days.TryGetValue(day, out var cur) ? DayUsage.Sum(cur, u) : u;
    }
    /// <summary>שם קובץ ← שם להצגה: מה שמותקן במחשב הזה, במחשבים האחרים, ומה שהופעל כאן.</summary>
    public Dictionary<string, string> Apps { get; set; } = new();
    public Dictionary<string, string> OtherApps { get; set; } = new();
    public Dictionary<string, string> SeenApps { get; set; } = new();
    public List<Grant> Grants { get; set; } = new();
    public List<Override> Pauses { get; set; } = new();
    public List<Override> Locks { get; set; } = new();
    public List<Override> NoInternet { get; set; } = new();
    public List<TimeRequest> Requests { get; set; } = new();
    public List<Reward> Rewards { get; set; } = new();
    public List<AuditEntry> Audit { get; set; } = new();
    public DateTimeOffset LastSeen { get; set; }
    /// <summary>עד מתי ההורים כבר ראו את ההתראות במחשב הזה.</summary>
    public DateTimeOffset AlertsSeen { get; set; }
}
