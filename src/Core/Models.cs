namespace FamilyGuard.Core;

public enum Role { Child, Guest, Parent }
public enum GrantKind { Time, App, Internet }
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

    public TimeUp TimeUp { get; set; } = TimeUp.Lock;
    public bool TimeUpNoInternet { get; set; } = true;
    public TimeUpApps TimeUpApps { get; set; } = TimeUpApps.All;
    public List<string> TimeUpList { get; set; } = new();

    public bool InternetEnabled { get; set; } = true;
    public List<AppRule> Apps { get; set; } = new();

    /// <summary>מצב שיעורי בית: רק התוכנות שברשימה מותרות.</summary>
    public bool HomeworkMode { get; set; }
    public List<string> HomeworkApps { get; set; } = new();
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
    /// <summary>כמה דקות הילד ביקש. 0 = לא ציין.</summary>
    public int Minutes { get; set; }
    public DateTimeOffset At { get; set; }
}

public class AuditEntry
{
    public DateTimeOffset At { get; set; }
    public string User { get; set; } = "";
    public string Text { get; set; } = "";
}

public class DayUsage
{
    public double Minutes { get; set; }
    public Dictionary<string, double> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public static DayUsage Sum(DayUsage a, DayUsage b)
    {
        var r = new DayUsage { Minutes = a.Minutes + b.Minutes };
        foreach (var x in a.Apps.Concat(b.Apps)) r.Apps[x.Key] = r.Apps.GetValueOrDefault(x.Key) + x.Value;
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
    public List<Grant> Grants { get; set; } = new();
    public List<Override> Pauses { get; set; } = new();
    public List<Override> Locks { get; set; } = new();
    public List<Override> NoInternet { get; set; } = new();
    public List<TimeRequest> Requests { get; set; } = new();
    public List<AuditEntry> Audit { get; set; } = new();
    public DateTimeOffset LastSeen { get; set; }
}
