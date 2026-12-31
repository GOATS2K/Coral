using System.Text.Json;

namespace Coral.Desktop.Playback;

/// <summary>A loaded part of a track. The engine and the player give seconds, the seek bar takes 0...1.</summary>
public readonly record struct LoadedRange(double Start, double End);

/// <summary>
/// Reads mpv's demuxer-cache-state and picks what goes to the player. mpv reports about four times a second while a
/// track loads. Longer ranges go at most twice a second. A new or moved start, and the end of the file, go at once.
/// Only mpv's event thread uses it.
/// </summary>
internal sealed class CachedRanges
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(0.5);
    /// <summary>In seconds: mpv drops audio played long ago, so a start can move a little each time.</summary>
    private const double Moved = 1;

    private EngineEvent.Cached? _last;
    private long _sentAt;

    /// <summary>What the player gets for this report; null for nothing.</summary>
    /// <param name="newFile">A file has just loaded: its first report always goes.</param>
    public EngineEvent.Cached? Next(string? state, bool newFile = false)
    {
        var now = Read(state);
        if (!newFile && _last is { } last && now.ToEnd == last.ToEnd && now.Ranges.Count == last.Ranges.Count)
        {
            if (now.Ranges.SequenceEqual(last.Ranges)) return null;
            var sameStarts = now.Ranges.Zip(last.Ranges, (a, b) => Math.Abs(a.Start - b.Start) < Moved).All(same => same);
            if (sameStarts && TimeProvider.System.GetElapsedTime(_sentAt) < Step) return null;
        }
        _last = now;
        _sentAt = TimeProvider.System.GetTimestamp();
        return now;
    }

    /// <param name="state">The property as mpv's JSON; null when mpv has none.</param>
    internal static EngineEvent.Cached Read(string? state)
    {
        if (state is null) return new EngineEvent.Cached([], false);
        try
        {
            using var json = JsonDocument.Parse(state);
            var ranges = json.RootElement.GetProperty("seekable-ranges").EnumerateArray()
                .Select(r => new LoadedRange(r.GetProperty("start").GetDouble(), r.GetProperty("end").GetDouble()))
                // mpv puts the one it reads now first. The last by time is the one that can reach the end.
                .OrderBy(r => r.Start).ToList();
            return new EngineEvent.Cached(ranges, json.RootElement.GetProperty("eof-cached").GetBoolean());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // The music goes on without the fill.
            Console.Error.WriteLine($"[Coral] mpv's demuxer-cache-state can't be read: {e.Message}");
            return new EngineEvent.Cached([], false);
        }
    }
}
