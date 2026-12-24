namespace Coral.Services;

/// <summary>The year an album is listed under, as the apps work it out (task 510).</summary>
public static class ReleaseYears
{
    /// <summary>
    /// The first four digits of the release date, else the release year. 0, nothing, and a year after next year (a
    /// file that says 2935) are no year. There is no lower limit: old recordings have early years.
    /// </summary>
    public static int? Of(int? releaseYear, string? releaseDate, DateTimeOffset now)
    {
        var year = releaseDate is { Length: >= 4 } d && int.TryParse(d[..4], out var fromDate) ? fromDate : releaseYear;
        return year is > 0 && year <= now.Year + 1 ? year : null;
    }
}
