namespace FamilyGuard.Core;

/// <summary>שעות כטקסט להורה: "15:00-18:00, 19:00-20:30".</summary>
public static class HoursText
{
    public static string Format(IEnumerable<TimeRange> r) =>
        string.Join(", ", r.Select(x => $"{x.Start / 60:00}:{x.Start % 60:00}-{x.End / 60:00}:{x.End % 60:00}"));

    public static List<TimeRange> Parse(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part =>
        {
            var p = part.Split('-', StringSplitOptions.TrimEntries);
            if (p.Length != 2) throw Bad(part);
            int a = Minute(p[0], part), b = Minute(p[1], part);
            if (b == 0) b = 1440;
            if (a >= b) throw new UserError($"שעת הסיום צריכה להיות אחרי שעת ההתחלה: {part}");
            return new TimeRange(a, b);
        }).ToList();

    static int Minute(string s, string part)
    {
        var p = s.Split(':');
        if (p.Length > 2 || !int.TryParse(p[0], out var h) || h is < 0 or > 24) throw Bad(part);
        int m = 0;
        if (p.Length == 2 && (!int.TryParse(p[1], out m) || m is < 0 or > 59)) throw Bad(part);
        return h * 60 + m <= 1440 ? h * 60 + m : throw Bad(part);
    }
    static UserError Bad(string p) => new($"לא הצלחתי להבין את השעות \"{p}\". דוגמה: 15:00-18:00");
}
