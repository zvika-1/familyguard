namespace FamilyGuard.Core;

/// <param name="Candles">כמה דקות לפני השקיעה מדליקים נרות, לפי מנהג המקום.</param>
public record City(string Name, double Lat, double Lon, int Candles = 20);

/// <summary>כניסת שבת וצאת שבת לפי המיקום, בחישוב מקומי בלי אינטרנט. אותו חישוב נמצא גם בטלפון (phone/src/model.js).</summary>
public static class Shabbat
{
    public const string DefaultCity = "ירושלים";
    public static readonly City[] Cities =
    [
        new("ירושלים", 31.778, 35.235, 40), new("תל אביב", 32.08, 34.78), new("חיפה", 32.79, 34.99, 30), new("באר שבע", 31.25, 34.79),
        new("אילת", 29.56, 34.95), new("אריאל", 32.10, 35.17), new("אשדוד", 31.80, 34.65), new("אשקלון", 31.67, 34.57), new("בית שמש", 31.75, 34.99),
        new("ביתר עילית", 31.70, 35.12), new("בני ברק", 32.08, 34.83), new("דימונה", 31.07, 35.03), new("חדרה", 32.43, 34.92), new("טבריה", 32.79, 35.53),
        new("מודיעין", 31.90, 35.01), new("נהריה", 33.01, 35.10), new("נתניה", 32.33, 34.86), new("עפולה", 32.61, 35.29), new("פתח תקווה", 32.09, 34.89),
        new("צפת", 32.97, 35.50), new("קריית שמונה", 33.21, 35.57), new("רחובות", 31.89, 34.81)
    ];
    public static City Find(string? name) => Cities.FirstOrDefault(c => c.Name == name) ?? Cities[0];

    /// <summary>מתי השמש מגיעה לזווית הזאת בערב, בדקות UTC מחצות (נוסחת NOAA).</summary>
    static double SunDown(DateTime date, City c, double zenith)
    {
        const double R = Math.PI / 180;
        double t = ((date.Date - new DateTime(2000, 1, 1)).TotalDays + 1.0 / 6) / 36525;
        double l = (280.46646 + t * 36000.76983) % 360 * R, m = (357.52911 + t * 35999.05029) * R, e = 0.016708634 - t * 0.000042037, om = (125.04 - 1934.136 * t) * R;
        double sun = l + ((1.914602 - 0.004817 * t) * Math.Sin(m) + 0.019993 * Math.Sin(2 * m) + 0.000289 * Math.Sin(3 * m) - 0.00569 - 0.00478 * Math.Sin(om)) * R;
        double tilt = (23.43929 - 0.0130042 * t + 0.00256 * Math.Cos(om)) * R, dec = Math.Asin(Math.Sin(tilt) * Math.Sin(sun)), y = Math.Pow(Math.Tan(tilt / 2), 2);
        double eq = 4 / R * (y * Math.Sin(2 * l) - 2 * e * Math.Sin(m) + 4 * e * y * Math.Sin(m) * Math.Cos(2 * l) - 0.5 * y * y * Math.Sin(4 * l) - 1.25 * e * e * Math.Sin(2 * m));
        double angle = Math.Acos(Math.Cos(zenith * R) / (Math.Cos(c.Lat * R) * Math.Cos(dec)) - Math.Tan(c.Lat * R) * Math.Tan(dec)) / R;
        return 720 - 4 * c.Lon - eq + 4 * angle;
    }
    /// <summary>הדלקת נרות, בדקות UTC מחצות.</summary>
    public static int EntryUtc(DateTime date, City c) => (int)Math.Floor(SunDown(date, c, 90.833) - c.Candles);
    /// <summary>צאת הכוכבים (השמש 8.5 מעלות מתחת לאופק), בדקות UTC מחצות.</summary>
    public static int ExitUtc(DateTime date, City c) => (int)Math.Ceiling(SunDown(date, c, 98.5));

    static int Local(DateTime date, int utc, TimeZoneInfo tz) =>
        (int)TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(date.Date.AddMinutes(utc), DateTimeKind.Utc), tz).TimeOfDay.TotalMinutes;
    /// <summary>בדקות מחצות, לפי שעון המחשב.</summary>
    public static int Entry(DateTime date, City c, TimeZoneInfo tz) => Local(date, EntryUtc(date, c), tz);
    public static int Exit(DateTime date, City c, TimeZoneInfo tz) => Local(date, ExitUtc(date, c), tz);

    static bool Holy(UserPolicy p, DateTime d) => d.DayOfWeek == DayOfWeek.Saturday || (p.HolidaysLikeShabbat && HebrewDays.IsHoliday(d.Date));

    /// <summary>
    /// החלון הפתוח באותו יום לפי כניסת שבת וצאת שבת. null = אין מגבלה כזאת היום.
    /// שבת וחג צמודים הם רצף אחד: נפתח רק אחרי האחרון שבהם.
    /// </summary>
    public static TimeRange? Window(UserPolicy p, DateTime date, City c, TimeZoneInfo tz)
    {
        if (p.ShabbatBefore is null && p.ShabbatAfter is null) return null;
        bool next = Holy(p, date.AddDays(1));
        if (Holy(p, date)) return p.ShabbatAfter is { } y ? new(next ? 1440 : Math.Min(1440, Exit(date, c, tz) + y), 1440) : null;
        return next && p.ShabbatBefore is { } x ? new(0, Math.Max(0, Entry(date, c, tz) - x)) : null;
    }

    public static string Clock(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
    /// <summary>להצגה להורים: "שבת הקרובה בירושלים: כניסה 16:00, יציאה 17:21".</summary>
    public static string Coming(DateTime today, string? city, TimeZoneInfo tz)
    {
        var c = Find(city); var sat = today.Date.AddDays(6 - (int)today.DayOfWeek);
        return $"השבת הקרובה ב{c.Name}: כניסה {Clock(Entry(sat.AddDays(-1), c, tz))}, יציאה {Clock(Exit(sat, c, tz))}";
    }
}
