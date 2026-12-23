using System.Globalization;
namespace FamilyGuard.Core;

/// <summary>חגים בארץ לפי הלוח העברי, בלי אינטרנט. אותו חישוב נמצא גם בטלפון (phone/src/model.js).</summary>
public static class HebrewDays
{
    static readonly HebrewCalendar Cal = new();

    /// <summary>ימים טובים: ראש השנה, כיפור, סוכות, שמחת תורה, פסח ושביעי של פסח, שבועות.</summary>
    public static bool IsHoliday(DateTime d)
    {
        int day = Cal.GetDayOfMonth(d), month = Cal.GetMonth(d), nisan = Cal.IsLeapYear(Cal.GetYear(d)) ? 8 : 7;      // בשנה מעוברת יש שני אדר
        return month == 1 ? day is 1 or 2 or 10 or 15 or 22 : month == nisan ? day is 15 or 21 : month == nisan + 2 && day == 6;
    }

    /// <summary>לפי איזה יום בהגדרות מתנהגים: חג כמו שבת (6), ערב חג כמו שישי (5).</summary>
    public static int Index(UserPolicy p, DateTime date)
    {
        int day = (int)date.DayOfWeek;
        if (!p.HolidaysLikeShabbat || day == 6) return day;
        return IsHoliday(date.Date) ? 6 : IsHoliday(date.Date.AddDays(1)) ? 5 : day;
    }
}
