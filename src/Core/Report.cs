namespace FamilyGuard.Core;

/// <summary>סיכום שימוש לתקופה, להצגה להורים. אותו חישוב כמו report ב-phone/src/model.js.</summary>
public record Report(double Total, double Homework, double? Before, int ActiveDays, List<(string Label, double Minutes)> Bars,
    List<(string Exe, double Minutes)> Apps, List<string> Sites, List<(string Site, string Why)> Blocked, int Images)
{
    /// <summary>תקופות בימים, ושם להצגה.</summary>
    public static readonly (int Days, string Name)[] Periods = [(1, "היום"), (7, "7 ימים"), (28, "4 שבועות"), (56, "8 שבועות")];

    public static Report Of(FamilyState s, string user, DateTime today, int days)
    {
        DayUsage At(int back) => PolicyEngine.Usage(s, user, PolicyEngine.DayKey(today.Date.AddDays(-back)));
        var use = Enumerable.Range(0, days).Select(At).ToList();
        // יום אחד מול הממוצע של 7 הימים שלפניו; תקופה מול התקופה שלפניה. 8 שבועות: אין עם מה להשוות, המידע נשמר 60 יום
        var prev = days == 56 ? [] : Enumerable.Range(days, days == 1 ? 7 : days).Select(At).Where(d => d.Minutes > 0).ToList();
        double? before = prev.Count == 0 ? null : days == 1 ? prev.Average(d => d.Minutes) : prev.Sum(d => d.Minutes);
        var bars = new List<(string, double)>();
        if (days == 7) for (int i = 6; i >= 0; i--) bars.Add(("אבגדהוש"[(int)today.AddDays(-i).DayOfWeek] + "׳", use[i].Minutes));
        if (days > 7) for (int w = days / 7 - 1; w >= 0; w--) bars.Add((today.AddDays(-w * 7 - 6).ToString("d.M"), use.Skip(w * 7).Take(7).Sum(d => d.Minutes)));
        return new(use.Sum(d => d.Minutes), use.Sum(d => d.Homework), before, use.Count(d => d.Minutes > 0), bars,
            use.SelectMany(d => d.Apps).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Sum(x => x.Value))).OrderByDescending(x => x.Item2).ToList(),
            use.SelectMany(d => d.Sites).GroupBy(x => x.Key).OrderByDescending(g => g.Sum(x => x.Value)).Select(g => g.Key).ToList(),
            use.SelectMany(d => d.Blocked).DistinctBy(x => x.Key).Select(x => (x.Key, x.Value)).ToList(), use.Sum(d => d.Images));
    }

    /// <summary>"יותר ב-20 דק׳ מהממוצע" וכדומה. null = אין עם מה להשוות.</summary>
    public static string? Compare(double now, double? before, int days, Func<double, string> dur)
    {
        if (before is not { } b) return null;
        var what = days switch { 1 => "מהממוצע ליום בשבוע שלפני", 7 => "מ-7 הימים שלפני", _ => "מ-4 השבועות שלפני" };
        return Math.Abs(now - b) < 1 ? "בערך כמו קודם" : $"{dur(Math.Abs(now - b))} {(now > b ? "יותר" : "פחות")} {what}";
    }
}
