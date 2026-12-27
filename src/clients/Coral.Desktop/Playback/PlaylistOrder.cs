using Coral.Desktop.Api;

namespace Coral.Desktop.Playback;

/// <summary>
/// The queue's order after the playlist it was started from is reordered (#560). "The playlist's tracks" are the queue
/// entries played from it; all others (Play next, Add to queue, autoplay) are "other entries".
/// </summary>
internal static class PlaylistOrder
{
    /// <summary>
    /// Gives each of the playlist's tracks its playlist entry. One from another device or an older version has none: it
    /// takes the first free entry with the same track, in <paramref name="entries"/>' order.
    /// </summary>
    public static List<QueueItem> Match(IReadOnlyList<QueueItem> items, Guid playlist, IReadOnlyList<PlaylistTrackDto> entries)
    {
        var taken = items.Where(q => q.Playlist == playlist).Select(q => q.PlaylistEntry).OfType<Guid>().ToHashSet();
        var free = entries.Where(e => !taken.Contains(e.Id)).GroupBy(e => e.Track.Id).ToDictionary(g => g.Key, g => new Queue<Guid>(g.Select(e => e.Id)));
        return items.Select(q => q.Playlist == playlist && q.PlaylistEntry is null && free.TryGetValue(q.Track.Id, out var same) && same.TryDequeue(out var entry)
            ? q with { PlaylistEntry = entry }
            : q).ToList();
    }

    /// <summary>
    /// The playlist's tracks in the playlist's order. While one of them plays, those above it come before it and those
    /// below it after it. While another entry plays, the tracks to come and the played ones are ordered on their own.
    /// Other entries stay on their side of the playing one.
    /// </summary>
    /// <param name="current">The playing entry's id.</param>
    /// <param name="entries">The playlist's entries in their new order.</param>
    public static List<QueueItem> Arrange(IReadOnlyList<QueueItem> items, Guid? current, Guid playlist, IReadOnlyList<PlaylistTrackDto> entries)
    {
        var rank = entries.Select((e, i) => new EntryRank(e.Id, i)).ToDictionary(r => r.Entry, r => r.Rank);
        var played = items.TakeWhile(q => q.Id != current).ToList();
        if (played.Count == items.Count) return Fill(items, InOrder(items)); // nothing here plays

        var playing = items[played.Count];
        var coming = items.Skip(played.Count + 1).ToList();
        var above = InOrder(played);
        var below = InOrder(coming);
        if (IsPlaylists(playing))
        {
            var all = InOrder(items);
            var at = all.IndexOf(playing);
            above = all.Take(at).ToList();
            below = all.Skip(at + 1).ToList();
        }
        return [.. Fill(played, above), playing, .. Fill(coming, below)];

        bool IsPlaylists(QueueItem q) => q.Playlist == playlist && q.PlaylistEntry is { } entry && rank.ContainsKey(entry);

        List<QueueItem> InOrder(IEnumerable<QueueItem> some) => some.Where(IsPlaylists).OrderBy(q => rank[q.PlaylistEntry!.Value]).ToList();

        // The other entries of this side among its new tracks. Those first on their side stay first; the rest keep the
        // number of playlist tracks behind them, so the last stay last.
        List<QueueItem> Fill(IReadOnlyList<QueueItem> side, List<QueueItem> tracks)
        {
            var before = side.Count(IsPlaylists);
            var passed = 0;
            var result = new List<QueueItem>();
            var next = 0;
            foreach (var q in side)
            {
                if (IsPlaylists(q))
                {
                    passed++;
                    continue;
                }
                var place = passed == 0 ? 0 : Math.Max(0, tracks.Count - (before - passed));
                while (next < place) result.Add(tracks[next++]);
                result.Add(q);
            }
            result.AddRange(tracks.Skip(next));
            return result;
        }
    }

    private sealed record EntryRank(Guid Entry, int Rank);
}
