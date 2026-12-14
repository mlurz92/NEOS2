using System.Globalization;

namespace NEOS.Core.Util;

/// <summary>Kalenderfunktionen: ISO-8601-Kalenderwochen, Feiertage (Sachsen), Altersberechnung.</summary>
public static class DateUtil
{
    public static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    public static int IsoWeek(DateOnly d) => ISOWeek.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue));
    public static int IsoWeekYear(DateOnly d) => ISOWeek.GetYear(d.ToDateTime(TimeOnly.MinValue));
    public static int IsoWeeksInYear(int isoYear) => ISOWeek.GetWeeksInYear(isoYear);

    /// <summary>Montag der ISO-Woche.</summary>
    public static DateOnly MondayOfIsoWeek(int isoYear, int week) =>
        DateOnly.FromDateTime(ISOWeek.ToDateTime(isoYear, week, DayOfWeek.Monday));

    public static DateOnly MondayOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>Verschiebt eine ISO-Woche um n Wochen (Jahreswechsel korrekt).</summary>
    public static (int year, int week) AddWeeks(int isoYear, int week, int n)
    {
        var m = MondayOfIsoWeek(isoYear, week).AddDays(7 * n);
        return (IsoWeekYear(m), IsoWeek(m));
    }

    public static DateOnly EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }

    /// <summary>Gesetzliche Feiertage Sachsen sowie Heiligabend/Silvester (als besondere Tage, nicht gesetzlich).</summary>
    public static Dictionary<DateOnly, (string name, bool legal)> Holidays(int year)
    {
        var e = EasterSunday(year);
        var bussUndBettag = new DateOnly(year, 11, 22); // letzter Mittwoch vor dem 23. November
        while (bussUndBettag.DayOfWeek != DayOfWeek.Wednesday) bussUndBettag = bussUndBettag.AddDays(-1);
        var r = new Dictionary<DateOnly, (string, bool)>
        {
            [new DateOnly(year, 1, 1)] = ("Neujahr", true),
            [e.AddDays(-2)] = ("Karfreitag", true),
            [e] = ("Ostersonntag", false),
            [e.AddDays(1)] = ("Ostermontag", true),
            [new DateOnly(year, 5, 1)] = ("Tag der Arbeit", true),
            [e.AddDays(39)] = ("Christi Himmelfahrt", true),
            [e.AddDays(49)] = ("Pfingstsonntag", false),
            [e.AddDays(50)] = ("Pfingstmontag", true),
            [new DateOnly(year, 10, 3)] = ("Tag der Deutschen Einheit", true),
            [new DateOnly(year, 10, 31)] = ("Reformationstag", true),
            [bussUndBettag] = ("Buß- und Bettag", true),
            [new DateOnly(year, 12, 24)] = ("Heiligabend", false),
            [new DateOnly(year, 12, 25)] = ("1. Weihnachtstag", true),
            [new DateOnly(year, 12, 26)] = ("2. Weihnachtstag", true),
            [new DateOnly(year, 12, 31)] = ("Silvester", false),
        };
        return r;
    }

    private static readonly Dictionary<int, Dictionary<DateOnly, (string name, bool legal)>> _hcache = new();
    public static (string name, bool legal)? Holiday(DateOnly d)
    {
        Dictionary<DateOnly, (string, bool)> h;
        lock (_hcache)
        {
            if (!_hcache.TryGetValue(d.Year, out h!)) { h = Holidays(d.Year); _hcache[d.Year] = h; }
        }
        return h.TryGetValue(d, out var v) ? v : null;
    }

    public static bool IsWeekend(DateOnly d) => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    /// <summary>
    /// Alter in vollendeten Jahren zum Stichtag. Bei vollständigem Geburtsdatum exakt;
    /// bei ausschließlich bekanntem Geburtsjahr wird die Jahresdifferenz geliefert (als approximativ zu werten).
    /// Liefert null, wenn kein Geburtsdatum/-jahr bekannt ist (fehlender Wert, kein Ersatzwert).
    /// </summary>
    public static int? AgeAt(DateOnly? birthDate, int? birthYear, DateOnly at)
    {
        if (birthDate is { } b)
        {
            int age = at.Year - b.Year;
            if (at.Month < b.Month || (at.Month == b.Month && at.Day < b.Day)) age--;
            return age < 0 ? null : age;
        }
        if (birthYear is { } y && y > 1850)
        {
            var a = at.Year - y;
            return a < 0 ? null : a;
        }
        return null;
    }

    public static DateOnly? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        string[] fmts = { "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "ddMMyyyy", "yyyyMMdd" };
        if (DateOnly.TryParseExact(s, fmts, De, DateTimeStyles.None, out var d)) return d;
        if (DateTime.TryParse(s, De, DateTimeStyles.None, out var dt)) return DateOnly.FromDateTime(dt);
        return null;
    }

    /// <summary>Parst Uhrzeiten: "8", "830", "8:30", "08.30", "0830".</summary>
    public static TimeOnly? ParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().Replace('.', ':').Replace(" Uhr", "");
        if (TimeOnly.TryParseExact(s, new[] { "H:mm", "HH:mm", "H:m" }, De, DateTimeStyles.None, out var t)) return t;
        var digits = new string(s.Where(char.IsDigit).ToArray());
        if (digits.Length is 1 or 2 && int.TryParse(digits, out var h) && h < 24) return new TimeOnly(h, 0);
        if (digits.Length is 3 or 4 && int.TryParse(digits, out var hm))
        {
            int hh = hm / 100, mm = hm % 100;
            if (hh < 24 && mm < 60) return new TimeOnly(hh, mm);
        }
        return null;
    }

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string De2(DateOnly d) => d.ToString("dd.MM.yyyy", De);
    public static string DeShort(DateOnly d) => d.ToString("dd.MM.", De);
    public static string WeekdayShort(DateOnly d) => De.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek).TrimEnd('.');
    public static string WeekdayLong(DateOnly d) => De.DateTimeFormat.GetDayName(d.DayOfWeek);
    public static string MonthName(int m) => De.DateTimeFormat.GetMonthName(m);

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    public static string NowIso() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
