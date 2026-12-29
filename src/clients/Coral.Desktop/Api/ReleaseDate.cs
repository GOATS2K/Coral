using System.Globalization;
using System.Text.RegularExpressions;

namespace Coral.Desktop.Api;

/// <summary>
/// When an album came out, with only the parts its files have: "2021", "2021-05" or "2021-05-14". A missing month or
/// day is never filled in.
/// </summary>
public sealed partial record ReleaseDate(int Year, int? Month = null, int? Day = null)
{
    /// <summary>The system's culture, kept by Program before it sets the invariant one.</summary>
    public static CultureInfo SystemCulture { get; set; } = CultureInfo.InvariantCulture;

    /// <summary>The album's date, or its year alone when the date can't be read; null without either.</summary>
    public static ReleaseDate? Of(AlbumDto a) => Parse(a.ReleaseDate) ?? (a.ReleaseYear > 0 ? new ReleaseDate(a.ReleaseYear) : null);

    /// <summary>Reads exactly the three forms the server sends; null for any other text and for a date that can't exist.</summary>
    public static ReleaseDate? Parse(string? text)
    {
        bool Is(string format) => DateOnly.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        if (text is null || !(Is("yyyy") || Is("yyyy-MM") || Is("yyyy-MM-dd"))) return null;
        int? Part(int at) => text.Length > at ? int.Parse(text.AsSpan(at, 2), CultureInfo.InvariantCulture) : null;
        return new ReleaseDate(int.Parse(text.AsSpan(0, 4), CultureInfo.InvariantCulture), Part(5), Part(8));
    }

    /// <summary>
    /// "14 May 2021", "May 2021" or "2021", in the culture's language and order.
    /// <paramref name="fullMonth"/>: the month's full name, for screen readers.
    /// </summary>
    public string Text(CultureInfo culture, bool fullMonth = false)
    {
        if (Month is not { } month) return Year.ToString(CultureInfo.InvariantCulture);
        // The invariant culture is a system with no language set.
        culture = (CultureInfo)(culture.Name.Length > 0 ? culture : CultureInfo.GetCultureInfo("en-GB")).Clone();
        // The year is the file's in every calendar. A culture without the Gregorian calendar writes its own calendar's
        // date, so it gets the Gregorian one of British English.
        var gregorian = culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault();
        if (gregorian is null) culture = (CultureInfo)CultureInfo.GetCultureInfo("en-GB").Clone();
        else culture.DateTimeFormat.Calendar = gregorian;

        var format = Day is null ? culture.DateTimeFormat.YearMonthPattern : WithoutWeekday(culture.DateTimeFormat.LongDatePattern);
        // Windows writes the era last in Arabic ("yyyy g"), and the space before it stays.
        format = Era().Replace(format, "").TrimEnd();
        if (!fullMonth) format = format.Replace("MMMM", "MMM");
        var text = new DateOnly(Year, month, Day ?? 1).ToString(format, culture);
        // Isolated, so a right-to-left date doesn't reorder the English text around it.
        return culture.TextInfo.IsRightToLeft ? $"\u2068{text}\u2069" : text;
    }

    /// <summary>
    /// .NET has no format of day, month and year with the month's name, so this cuts the weekday from the long date:
    /// "dddd, d MMMM yyyy" → "d MMMM yyyy", "yyyy. MMMM d., dddd" → "yyyy. MMMM d.".
    /// </summary>
    private static string WithoutWeekday(string format)
    {
        var parts = FormatPart().Matches(format).Select(m => m.Value).ToList();
        var weekday = parts.FindIndex(p => p.StartsWith("ddd", StringComparison.Ordinal));
        if (weekday < 0) return format;
        static bool IsDate(string p) => p[0] is 'M' or 'y' || p is "d" or "dd";
        if (weekday < parts.FindIndex(IsDate)) return string.Concat(parts.Skip(parts.FindIndex(IsDate)));
        if (weekday > parts.FindLastIndex(IsDate)) return string.Concat(parts.Take(weekday)).TrimEnd(' ', ',', '،');
        // The weekday is between the others (Bashkir).
        return "d MMMM yyyy";
    }

    /// <summary>Quoted text, a run of one letter of the date, or what is between them.</summary>
    [GeneratedRegex("'[^']*'|d+|M+|y+|[^'dMy]+")]
    private static partial Regex FormatPart();

    /// <summary>"AD", outside quoted text.</summary>
    [GeneratedRegex(@"(?<=^(?:[^']|'[^']*')*)g+ ?")]
    private static partial Regex Era();
}
