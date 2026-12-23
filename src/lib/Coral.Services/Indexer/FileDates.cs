namespace Coral.Services.Indexer;

/// <summary>
/// When a file came into the library, by its dates on disk. An album found in a folder's first scan gets the oldest of
/// its files' dates as its added date.
/// </summary>
public static class FileDates
{
    /// <summary>Older dates are taken as wrong: a clock that was never set, or a FAT default of 1980.</summary>
    private static readonly DateTime Earliest = new(1995, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Allows for a NAS whose clock is a little ahead of the server's.</summary>
    private static readonly TimeSpan Skew = TimeSpan.FromDays(1);

    /// <summary>
    /// The older of the created and modified dates, or null when neither is from 1995 up to now. A copied file has a new
    /// created date and its old modified date. On Linux without a birth time, .NET gives the older of the change and
    /// modify times as the created date.
    /// </summary>
    public static DateTime? Added(DateTime createdUtc, DateTime modifiedUtc, DateTime nowUtc)
    {
        DateTime? oldest = null;
        foreach (var date in new[] { createdUtc, modifiedUtc })
        {
            if (date < Earliest || date > nowUtc + Skew) continue;
            if (oldest == null || date < oldest) oldest = date;
        }
        return oldest;
    }

    /// <inheritdoc cref="Added(DateTime, DateTime, DateTime)"/>
    public static DateTime? Added(FileInfo file) =>
        Added(file.CreationTimeUtc, file.LastWriteTimeUtc, DateTime.UtcNow);

    /// <summary>The older of two dates, where null is no date.</summary>
    public static DateTime? Older(DateTime? a, DateTime? b) =>
        a == null ? b : b == null ? a : a < b ? a : b;
}
