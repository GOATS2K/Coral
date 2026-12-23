using System.Globalization;
using Coral.Dto.Models;

namespace Coral.Services;

/// <summary>What the Tracks page sorts and finds on, for one track.</summary>
public record TrackListKey(Guid Id, string Title, string Album, int DurationInSeconds, string ArtistLine, IReadOnlyList<string> ArtistNames);

/// <summary>
/// The Tracks page's order and Find, as Coral.Web has them: localeCompare with sensitivity 'base' and numeric
/// (accents and case ignored, "2" before "10"), Find in the title, album and any artist.
/// </summary>
public static class TrackListOrder
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    private const CompareOptions SortOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace |
        CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth | CompareOptions.NumericOrdering;

    private const CompareOptions FindOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace |
        CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth;

    public static List<TrackListKey> Sort(IEnumerable<TrackListKey> tracks, TrackSort sort)
    {
        Func<TrackListKey, string> key = sort switch
        {
            TrackSort.Artist => t => t.ArtistLine,
            TrackSort.Album => t => t.Album,
            _ => t => t.Title,
        };
        // Sort keys once per track: comparing strings with these options again on every compare is about 10 times slower.
        return tracks
            .Select(t => new SortedTrack(t, Compare.GetSortKey(key(t), SortOptions), Compare.GetSortKey(t.Title, SortOptions)))
            .OrderBy(s => s.Key, SortKeyComparer.Instance)
            .ThenBy(s => s.Title, SortKeyComparer.Instance)
            .ThenBy(s => s.Track.Id)
            .Select(s => s.Track)
            .ToList();
    }

    /// <summary>The Find rule. An empty or blank text matches every track.</summary>
    public static Func<TrackListKey, bool> Matches(string? find)
    {
        var q = find?.Trim();
        if (string.IsNullOrEmpty(q)) return _ => true;
        return t => Contains(t.Title, q) || Contains(t.Album, q) || t.ArtistNames.Any(a => Contains(a, q));
    }

    public static bool HasText(string? find) => !string.IsNullOrWhiteSpace(find);

    private static bool Contains(string text, string q) => Compare.IndexOf(text, q, FindOptions) >= 0;

    private record SortedTrack(TrackListKey Track, SortKey Key, SortKey Title);

    private sealed class SortKeyComparer : IComparer<SortKey>
    {
        public static readonly SortKeyComparer Instance = new();
        public int Compare(SortKey? x, SortKey? y) => SortKey.Compare(x!, y!);
    }
}

/// <summary>
/// A shuffle's order with no state on the server: each track's place is a hash of the seed and its id. The same seed
/// gives the same order, so a cursor (the last track played) is enough to get the next tracks, and none comes twice.
/// </summary>
public static class ShuffleOrder
{
    public static ulong Key(Guid seed, Guid trackId)
    {
        var s = seed.ToByteArray();
        var t = trackId.ToByteArray();
        var h = Mix(BitConverter.ToUInt64(s, 0) ^ BitConverter.ToUInt64(t, 0));
        return Mix(h ^ BitConverter.ToUInt64(s, 8) ^ Mix(BitConverter.ToUInt64(t, 8)));
    }

    /// <summary>The tracks after <paramref name="after"/> in the seed's order (from the start when null).</summary>
    public static IEnumerable<Guid> After(IEnumerable<Guid> trackIds, Guid seed, Guid? after)
    {
        var ordered = trackIds.Select(id => new Place(Key(seed, id), id));
        if (after is { } cursor)
        {
            var from = new Place(Key(seed, cursor), cursor);
            ordered = ordered.Where(p => p.CompareTo(from) > 0);
        }
        return ordered.Order().Select(p => p.Id);
    }

    // SplitMix64's finaliser.
    private static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private readonly record struct Place(ulong Key, Guid Id) : IComparable<Place>
    {
        public int CompareTo(Place other) => Key != other.Key ? Key.CompareTo(other.Key) : Id.CompareTo(other.Id);
    }
}
