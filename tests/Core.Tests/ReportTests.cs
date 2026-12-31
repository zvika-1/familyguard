using FamilyGuard.Core;

public class ReportTests
{
    static readonly DateTime Today = new(2026, 12, 23);      // יום רביעי
    static FamilyState State(Func<int, double> minutes, int days = 60)
    {
        var s = new FamilyState(); s.Usage["a"] = new();
        for (int i = 0; i < days; i++) if (minutes(i) > 0) s.Usage["a"][PolicyEngine.DayKey(Today.AddDays(-i))] = new() { Minutes = minutes(i), Apps = { ["x.exe"] = minutes(i) }, Sites = { ["s.com"] = 1 }, Images = 1 };
        return s;
    }

    [Fact] public void PeriodsAndComparison()
    {
        var s = State(i => i < 7 ? 20 : 10);
        var d = Report.Of(s, "a", Today, 1); Assert.Equal((20, (6 * 20 + 10) / 7.0), (d.Total, d.Before!.Value)); Assert.Empty(d.Bars);
        var w = Report.Of(s, "a", Today, 7); Assert.Equal((140, 70.0, 7, 7), (w.Total, w.Before, w.ActiveDays, w.Images)); Assert.Equal("ה׳ ו׳ ש׳ א׳ ב׳ ג׳ ד׳", string.Join(" ", w.Bars.Select(b => b.Label)));
        var m = Report.Of(s, "a", Today, 28); Assert.Equal((350, 280.0, 4), (m.Total, m.Before, m.Bars.Count)); Assert.Equal(("17.12", 140), m.Bars[^1]);
        var all = Report.Of(s, "a", Today, 56); Assert.Null(all.Before); Assert.Equal((8, 630), (all.Bars.Count, all.Total));
        var none = Report.Of(new(), "a", Today, 7); Assert.Equal((0, null, 0), (none.Total, none.Before, none.ActiveDays));
        Assert.Null(Report.Compare(5, null, 7, x => $"{x}")); Assert.StartsWith("70 יותר", Report.Compare(140, 70, 7, x => $"{x}")); Assert.StartsWith("3 פחות", Report.Compare(7, 10, 1, x => $"{x}"));
    }
}
