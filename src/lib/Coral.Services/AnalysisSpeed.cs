using System.Collections.Immutable;

namespace Coral.Services;

/// <summary>
/// How fast sound analysis, or learning the library for mixes, goes: the times a track was finished over the last 10 minutes, and the time left
/// for the tracks that still wait. The times are an immutable queue swapped in one step, so the analysis jobs that run
/// at once can add to it without a lock.
/// </summary>
public sealed class AnalysisSpeed(TimeProvider time)
{
    /// <summary>The speed comes from the tracks finished this long ago at most.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>
    /// A longer gap between two tracks is a new run: the window starts again. It also means the analysis stalled, so
    /// no time is given once the last track is this old.
    /// </summary>
    public static readonly TimeSpan IdleGap = TimeSpan.FromMinutes(2);

    /// <summary>The window must cover this long before the speed means something.</summary>
    public static readonly TimeSpan MinSpan = TimeSpan.FromMinutes(2);

    /// <summary>The window must hold this many tracks before the speed means something.</summary>
    public const int MinTracks = 10;

    /// <summary>The finish times, oldest first, and the newest one.</summary>
    private sealed record Times(ImmutableQueue<DateTimeOffset> Queue, DateTimeOffset? Last);

    private Times _finished = new([], null);

    /// <summary>The analyser ended a track (stored or failed).</summary>
    public void Finished()
    {
        var now = time.GetUtcNow();
        ImmutableInterlocked.Update(ref _finished, t =>
        {
            // A real idle gap: a new run, so the time before it doesn't slow its speed.
            var q = t.Last is { } last && now - last > IdleGap ? [] : t.Queue;
            return new Times(Trim(q.Enqueue(now), now), now);
        });
    }

    /// <summary>
    /// About how many seconds the remaining tracks take at the speed of the last 10 minutes. Null while that speed means
    /// nothing yet (fewer than 10 tracks, or less than 2 minutes), when the analysis stalled, and when nothing remains.
    /// </summary>
    public int? SecondsLeft(int remaining)
    {
        if (remaining <= 0) return null;
        var now = time.GetUtcNow();
        var times = Trim(Volatile.Read(ref _finished).Queue, now).ToList();
        if (times.Count < MinTracks) return null;
        var first = times[0];
        var last = times[^1];
        if (now - last > IdleGap || last - first < MinSpan) return null;
        var secondsPerTrack = (last - first).TotalSeconds / (times.Count - 1);
        return (int)Math.Round(remaining * secondsPerTrack);
    }

    private static ImmutableQueue<DateTimeOffset> Trim(ImmutableQueue<DateTimeOffset> q, DateTimeOffset now)
    {
        while (!q.IsEmpty && now - q.Peek() > Window) q = q.Dequeue();
        return q;
    }
}
