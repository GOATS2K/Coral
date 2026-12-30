using System.Globalization;
using Coral.Dto.Models;

namespace Coral.Services;

/// <summary>What the Tracks page sorts and finds on, for one track.</summary>
public record TrackListKey(Guid Id, string Title, string Album, string ArtistLine, IReadOnlyList<string> ArtistNames);

/// <summary>The files' own modified dates, by track, and of each album's most recently modified file.</summary>
public record ModifiedDates(IReadOnlyDictionary<Guid, DateTime> Tracks, IReadOnlyDictionary<Guid, DateTime> Albums);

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

    public static List<TrackListKey> Sort(IEnumerable<TrackListKey> tracks, TrackSort sort, ModifiedDates? modified = null)
    {
        Func<TrackListKey, string> key = sort switch
        {
            TrackSort.Artist => t => t.ArtistLine,
            TrackSort.Album => t => t.Album,
            TrackSort.Modified => _ => "",
            _ => t => t.Title,
        };
        // Sort keys once per track: comparing strings with these options again on every compare is about 10 times slower.
        return tracks
            .Select(t => new SortedTrack(t, Compare.GetSortKey(key(t), SortOptions), Compare.GetSortKey(t.Title, SortOptions)))
            .OrderByDescending(s => modified?.Tracks.GetValueOrDefault(s.Track.Id))
            .ThenBy(s => s.Key, SortKeyComparer.Instance)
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
/// The Tracks list's keys, kept in memory for a short time: loading them for 30,000 tracks takes about half a second,
/// and every page of the list needs them. A scan empties it when its tracks are saved and when it ends (as it tells
/// the apps to load again), and anything else that changes names shows within <see cref="KeepFor"/>.
/// </summary>
public sealed class TrackListCache(TimeProvider? clock = null)
{
    private readonly TimeProvider _time = clock ?? TimeProvider.System;

    public static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(30);

    private sealed record Kept(IReadOnlyList<TrackListKey> Keys, DateTimeOffset At, long Version);

    private sealed record KeptDates(ModifiedDates Dates, long Version);

    private Kept? _kept;
    private KeptDates? _dates;
    private long _version;

    /// <summary>Take it before loading the keys and pass it to <see cref="Keep"/>.</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>The kept keys, or null when they are too old or a <see cref="Clear"/> came after their load began.</summary>
    public IReadOnlyList<TrackListKey>? Keys =>
        Volatile.Read(ref _kept) is { } k && k.Version == Version && _time.GetUtcNow() - k.At < KeepFor ? k.Keys : null;

    /// <param name="version">The <see cref="Version"/> from before the load.</param>
    public void Keep(IReadOnlyList<TrackListKey> keys, long version) =>
        Volatile.Write(ref _kept, new Kept(keys, _time.GetUtcNow(), version));

    /// <summary>The kept dates, or null. Only a scan changes them, so they stay until the next <see cref="Clear"/>.</summary>
    public ModifiedDates? Dates => Volatile.Read(ref _dates) is { } d && d.Version == Version ? d.Dates : null;

    /// <param name="version">The <see cref="Version"/> from before the load.</param>
    public void Keep(ModifiedDates dates, long version) => Volatile.Write(ref _dates, new KeptDates(dates, version));

    public void Clear()
    {
        Interlocked.Increment(ref _version);
        Volatile.Write(ref _kept, null);
        Volatile.Write(ref _dates, null);
    }
}
