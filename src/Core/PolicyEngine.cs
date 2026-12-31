namespace FamilyGuard.Core;

/// <param name="SitesOnly">האינטרנט חסום, אבל הורה אישר אתר: רק האתרים שאושרו נפתחים.</param>
/// <param name="Limited">הזמן נגמר, אבל ההורים בחרו שהילד יישאר מחובר עם הגבלות.</param>
public record Decision(bool Allowed, string Reason, int? MinutesLeft, bool Internet, bool Paused, bool Limited = false, bool SitesOnly = false);

/// <summary>כל ההחלטות במקום אחד, בלי תלות ב-Windows, כדי שאפשר יהיה לבדוק הכול.</summary>
public static class PolicyEngine
{
    public static string DayKey(DateTime local) => local.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    static bool Active(IEnumerable<Override> list, string user, DateTimeOffset now) =>
        list.Any(o => (o.UserId == "*" || o.UserId == user) && o.Until > now);

    static IEnumerable<Grant> ActiveGrants(FamilyState s, string user, GrantKind kind, DateTimeOffset now) =>
        s.Grants.Where(g => g.UserId == user && g.Kind == kind && g.Until > now);

    public static IEnumerable<string> GrantedSites(FamilyState s, string user, DateTimeOffset now) => ActiveGrants(s, user, GrantKind.Site, now).Select(g => g.Value);

    /// <summary>איזו רמה של הסתרת תמונות חלה עכשיו.</summary>
    public static ImageLevel Images(UserPolicy p, FamilyState s, DateTimeOffset now) =>
        p.Role == Role.Parent || !p.Enabled || Active(s.Pauses, p.Id, now) || ActiveGrants(s, p.Id, GrantKind.Images, now).Any() ? ImageLevel.Off : p.Images;

    /// <summary>המחשב הזה ועוד כל המחשבים האחרים של המשפחה.</summary>
    public static DayUsage Usage(FamilyState s, string user, string day)
    {
        static DayUsage? Of(Dictionary<string, Dictionary<string, DayUsage>> d, string user, string day) => d.TryGetValue(user, out var x) ? x.GetValueOrDefault(day) : null;
        var (mine, other) = (Of(s.Usage, user, day), Of(s.OtherUsage, user, day));
        return mine is null ? other ?? new() : other is null ? mine : DayUsage.Sum(mine, other);
    }

    /// <summary>דקות מפרסים שהילד בחר להשתמש בהן ביום הזה.</summary>
    public static int Bonus(FamilyState s, string user, string day) => s.Rewards.Where(r => r.UserId == user && r.UsedDay == day).Sum(r => r.Minutes);

    /// <summary>השבוע מתחיל ביום ראשון.</summary>
    public static double WeekMinutes(FamilyState s, string user, DateTime local)
    {
        var start = local.Date.AddDays(-(int)local.DayOfWeek);
        return Enumerable.Range(0, 7).Sum(i => Usage(s, user, DayKey(start.AddDays(i))).Minutes);
    }

    static int WeekBonus(FamilyState s, string user, DateTime local) => Enumerable.Range(0, 7).Sum(i => Bonus(s, user, DayKey(local.Date.AddDays(i - (int)local.DayOfWeek))));

    public static Decision Evaluate(UserPolicy p, FamilyState s, DateTimeOffset now, TimeZoneInfo tz, City? city = null)
    {
        if (p.Role == Role.Parent) return new(true, "", null, true, false);

        // נעילה יזומה גוברת על הכול, גם על השהיה
        var locked = s.Locks.Where(o => (o.UserId == "*" || o.UserId == p.Id) && o.Until > now).ToList();
        if (locked.Count > 0) return new(false, "ההורים נעלו את המחשב", 0, false, false);

        bool netCut = Active(s.NoInternet, p.Id, now);
        if (!p.Enabled || Active(s.Pauses, p.Id, now)) return new(true, "", null, !netCut, true);
        bool site = !netCut && GrantedSites(s, p.Id, now).Any();

        bool approved = ActiveGrants(s, p.Id, GrantKind.Internet, now).Any();
        bool net = !netCut && ((p.InternetEnabled && !(p.HomeworkMode && p.HomeworkNoInternet)) || approved);
        var local = TimeZoneInfo.ConvertTime(now, tz).DateTime;

        double? left = Remaining(p, s, local, tz, city ?? Shabbat.Cities[0], out var reason);

        // תוספת זמן שאישר הורה: מותר לפחות עד סוף התוספת
        var extra = ActiveGrants(s, p.Id, GrantKind.Time, now).Select(g => (g.Until - now).TotalMinutes).DefaultIfEmpty(0).Max();
        if (extra > 0 && left is not null) { left = Math.Max(left.Value, extra); reason = ""; }

        if (left is null) return new(true, "", null, net, false, SitesOnly: site && !net);
        if (left <= 0) return p.TimeUp == TimeUp.Limit
            ? new(true, reason, 0, net && (!p.TimeUpNoInternet || approved), false, Limited: true, SitesOnly: site && !(net && (!p.TimeUpNoInternet || approved)))
            : new(false, reason, 0, net, false);
        return new(true, "", (int)Math.Ceiling(left.Value), net, false, SitesOnly: site && !net);
    }

    /// <summary>דקות שנותרו לפי שעות ומכסות. null = אין הגבלה.</summary>
    static double? Remaining(UserPolicy p, FamilyState s, DateTime local, TimeZoneInfo tz, City city, out string reason)
    {
        reason = "";
        double? left = null;
        int day = HebrewDays.Index(p, local);

        if (UntilHoursEnd(p, local, tz, city) is { } h)
        {
            left = h;
            if (h <= 0) { reason = ClosedReason(p, local, tz, city); return 0; }
        }
        if (p.FreeHomework) return left;                // שיעורי בית שלא על חשבון הזמן: רק השעות קובעות
        if (p.DailyMinutes.TryGetValue(day, out var daily))
        {
            var r = daily + Bonus(s, p.Id, DayKey(local)) - Usage(s, p.Id, DayKey(local)).Minutes;
            if (r <= 0) { reason = "הזמן היומי נגמר"; return 0; }
            left = Math.Min(left ?? r, r);
        }
        if (p.WeeklyMinutes is { } weekly)
        {
            var r = weekly + WeekBonus(s, p.Id, local) - WeekMinutes(s, p.Id, local);
            if (r <= 0) { reason = "הזמן השבועי נגמר"; return 0; }
            left = Math.Min(left ?? r, r);
        }
        return left;
    }

    /// <summary>השעות הפתוחות בתאריך הזה, אחרי כניסת שבת וצאת שבת. null = כל היום.</summary>
    static List<TimeRange>? Open(UserPolicy p, DateTime date, TimeZoneInfo tz, City city)
    {
        var hours = p.Hours.GetValueOrDefault(HebrewDays.Index(p, date));
        if (Shabbat.Window(p, date, city, tz) is not { } w) return hours;
        // "שבת סגורה" יחד עם "נפתח אחרי צאת שבת": מוצאי שבת פתוחים
        if (hours is null || (hours.Count == 0 && w.Start > 0)) hours = [new(0, 1440)];
        return hours.Select(r => new TimeRange(Math.Max(r.Start, w.Start), Math.Min(r.End, w.End))).Where(r => r.Start < r.End).ToList();
    }

    static string ClosedReason(UserPolicy p, DateTime local, TimeZoneInfo tz, City city)
    {
        double minute = local.TimeOfDay.TotalMinutes;
        if (Shabbat.Window(p, local.Date, city, tz) is { } w)
        {
            if (minute < w.Start && w.Start < 1440) return $"המחשב ייפתח אחרי צאת {(local.DayOfWeek == DayOfWeek.Saturday ? "שבת" : "החג")}, ב-{Shabbat.Clock(w.Start)}";
            if (minute >= w.End) return $"זמן השימוש לפני {(local.DayOfWeek == DayOfWeek.Friday ? "שבת" : "החג")} נגמר";
        }
        return "עכשיו מחוץ לשעות המותרות";
    }

    /// <summary>דקות עד סוף הרצף המותר, כולל רצף שעובר את חצות. null = אין הגבלת שעות ביממה הקרובה.</summary>
    static double? UntilHoursEnd(UserPolicy p, DateTime local, TimeZoneInfo tz, City city)
    {
        if (p.Hours.Count == 0 && p.ShabbatBefore is null && p.ShabbatAfter is null) return null;
        double total = 0;
        double minute = local.TimeOfDay.TotalMinutes;
        for (int i = 0; i < 8 && total < 1440; i++)
        {
            double end = 1440;
            if (Open(p, local.Date.AddDays(i), tz, city) is { } ranges)
            {
                end = minute;
                // טווחים צמודים או חופפים נחשבים לרצף אחד
                foreach (var r in ranges.OrderBy(r => r.Start))
                    if (r.Start <= end && r.End > end) end = r.End;
            }
            total += end - minute;
            if (end < 1440) return total < 1440 ? total : null;
            minute = 0;
        }
        return null;
    }

    public static string? AppBlockReason(UserPolicy p, FamilyState s, string exe, DateTimeOffset now, TimeZoneInfo tz, City? city = null)
    {
        if (p.Role == Role.Parent || !p.Enabled || Active(s.Pauses, p.Id, now)) return null;
        if (ActiveGrants(s, p.Id, GrantKind.App, now).Any(g => Same(g.Value, exe))) return null;
        if (p.TimeUp == TimeUp.Limit && p.TimeUpApps != TimeUpApps.All && Evaluate(p, s, now, tz, city).Limited
            && p.TimeUpList.Any(a => Same(a, exe)) != (p.TimeUpApps == TimeUpApps.Only)) return "הזמן נגמר";
        if (p.HomeworkMode && !p.HomeworkApps.Any(a => Same(a, exe))) return "מצב שיעורי בית פעיל";

        var rule = p.Apps.FirstOrDefault(a => Same(a.Exe, exe));
        if (rule is null) return null;
        if (rule.DailyMinutes is not { } limit) return "התוכנה חסומה";
        var local = TimeZoneInfo.ConvertTime(now, tz).DateTime;
        var used = Usage(s, p.Id, DayKey(local)).Apps.GetValueOrDefault(NormalizeExe(exe));
        return used >= limit ? "נגמר הזמן היומי לתוכנה" : null;
    }

    public static string NormalizeExe(string s)
    {
        s = s.Trim().ToLowerInvariant();
        return s.Length == 0 || s.EndsWith(".exe") ? s : s + ".exe";
    }
    static bool Same(string a, string b) => NormalizeExe(a) == NormalizeExe(b);
}
