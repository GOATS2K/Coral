using System.Linq.Expressions;
using Coral.Database.Models;

namespace Coral.Services;

/// <summary>
/// When a play counts (Last.fm's rule): once the user has heard half the track or 4 minutes, whichever comes first.
/// A play with no listened time (an older app, or a play from before it was stored) counts.
/// </summary>
public static class PlayCounting
{
    /// <summary>A play counts after this many seconds, however long the track.</summary>
    public const int MaxSeconds = 240;

    /// <summary>The listened seconds a play of a track this long needs to count: half of it (rounded up), at most 4 minutes.</summary>
    public static int Threshold(int durationSeconds) =>
        Math.Min((Math.Max(0, durationSeconds) + 1) / 2, MaxSeconds);

    public static bool Counts(int? listenedSeconds, int durationSeconds) =>
        listenedSeconds == null || listenedSeconds >= Threshold(durationSeconds);

    /// <summary>
    /// <see cref="Counts"/> as a query filter. Written with * and || only so EF turns it into SQL;
    /// listened * 2 >= duration is the same test as listened >= half the duration, rounded up.
    /// </summary>
    public static readonly Expression<Func<TrackPlay, bool>> Counted = p =>
        p.ListenedSeconds == null
        || p.ListenedSeconds * 2 >= p.Track.DurationInSeconds
        || p.ListenedSeconds >= MaxSeconds;
}
