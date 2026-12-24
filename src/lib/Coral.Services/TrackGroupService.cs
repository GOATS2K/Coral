using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>One label, genre or year, or the compilations. Exactly one is set.</summary>
public record TrackGroup(Guid? LabelId = null, Guid? GenreId = null, int? Year = null, bool Compilations = false)
{
    public bool IsOne => (LabelId != null ? 1 : 0) + (GenreId != null ? 1 : 0) + (Year != null ? 1 : 0) + (Compilations ? 1 : 0) == 1;
}

public enum TrackGroupOutcome
{
    Done,
    LabelNotFound,
    GenreNotFound,
}

public record TrackGroupTracks(TrackGroupOutcome Outcome, List<SimpleTrackDto> Tracks);

public interface ITrackGroupService
{
    /// <summary>
    /// The group's tracks to play. In order: its releases newest or oldest first (albums without a year last), each
    /// album in disc and track order. Shuffled: as <see cref="ILibraryService.GetShuffle"/> with no Find, without
    /// tracks over 20 minutes and the user's hidden tracks, unless that leaves none. At most <paramref name="limit"/>.
    /// A label or genre is found by the id of any of its spellings (<see cref="MergedNames"/>).
    /// </summary>
    Task<TrackGroupTracks> GetTracks(TrackGroup group, ReleaseOrder order, bool shuffle, int limit);
}

/// <param name="names">The server's one cache of the merged names (a singleton); null: read them each time.</param>
public class TrackGroupService(CoralDbContext context, ILibraryService library, MergedNamesCache? names = null,
    TimeProvider? clock = null) : ITrackGroupService
{
    private readonly TimeProvider _time = clock ?? TimeProvider.System;

    private sealed record Row(Guid Id, Guid AlbumId, int SortIndex, int Seconds, bool Hidden, string Album,
        int? ReleaseYear, string? ReleaseDate);

    public async Task<TrackGroupTracks> GetTracks(TrackGroup group, ReleaseOrder order, bool shuffle, int limit)
    {
        var now = _time.GetUtcNow();
        // An id the kept names don't know may be new: they are read again then
        var merged = names != null
            ? await names.Get(context, group.GenreId is { } g ? [g] : [], group.LabelId is { } l ? [l] : [])
            : await MergedNames.Load(context);
        IQueryable<Track> tracks;
        if (group.LabelId is { } labelId)
        {
            if (!merged.Labels.TryGetValue(labelId, out var label))
                return new TrackGroupTracks(TrackGroupOutcome.LabelNotFound, []);
            var spellings = merged.LabelSpellings[label.Id];
            tracks = context.Tracks.Where(t => t.Album.LabelId != null && spellings.Contains(t.Album.LabelId.Value));
        }
        else if (group.GenreId is { } genreId)
        {
            if (!merged.Genres.TryGetValue(genreId, out var genre))
                return new TrackGroupTracks(TrackGroupOutcome.GenreNotFound, []);
            var spellings = merged.GenreSpellings[genre.Id];
            // The tracks that have the genre: one Hip Hop track on a compilation plays alone
            tracks = context.Tracks.Where(t => t.GenreLinks.Any(l => spellings.Contains(l.GenreId)));
        }
        else if (group.Year is { } year)
        {
            if (ReleaseYears.Of(year, null, now) == null)
                return new TrackGroupTracks(TrackGroupOutcome.Done, []);
            // Every album the year could be: ReleaseYears.Of decides below
            var prefix = year.ToString("D4");
            tracks = context.Tracks.Where(t => t.Album.ReleaseYear == year || t.Album.ReleaseDate!.StartsWith(prefix));
        }
        else
        {
            tracks = context.Tracks.Where(t => t.Album.Type == AlbumType.Compilation);
        }

        // The query filter makes ExcludedTracks the signed-in user's hidden tracks
        var rows = await tracks.AsNoTracking()
            .Select(t => new Row(t.Id, t.AlbumId, t.SortIndex, t.DurationInSeconds,
                context.ExcludedTracks.Any(e => e.TrackId == t.Id), t.Album.Name, t.Album.ReleaseYear, t.Album.ReleaseDate))
            .ToListAsync();
        if (group.Year is { } wanted)
            rows = rows.Where(r => ReleaseYears.Of(r.ReleaseYear, r.ReleaseDate, now) == wanted).ToList();

        var ids = shuffle ? Shuffled(rows, limit) : InOrder(rows, order, now).Take(limit).Select(r => r.Id).ToList();
        var loaded = await library.GetTracksById(ids);
        return new TrackGroupTracks(TrackGroupOutcome.Done, ids.Where(loaded.ContainsKey).Select(id => loaded[id]).ToList());
    }

    private static List<Guid> Shuffled(List<Row> rows, int limit)
    {
        var pool = rows.Where(r => r.Seconds <= LibraryService.ShuffleMaxSeconds && !r.Hidden).ToList();
        // A label of mixes only still plays
        if (pool.Count == 0) pool = rows;
        var ids = pool.Select(r => r.Id).ToArray();
        Random.Shared.Shuffle(ids);
        return ids.Take(limit).ToList();
    }

    /// <summary>
    /// By the release's year, newest or oldest first, and in a year by its date (a full date before a month, a month
    /// before the year alone), as the apps sort releases. Albums without a year come last, then each album in order.
    /// </summary>
    private static IEnumerable<Row> InOrder(List<Row> rows, ReleaseOrder order, DateTimeOffset now)
    {
        var albums = rows.GroupBy(r => r.AlbumId).Select(g =>
        {
            var first = g.First();
            return new
            {
                Tracks = g.OrderBy(r => r.SortIndex).ThenBy(r => r.Id),
                Year = ReleaseYears.Of(first.ReleaseYear, first.ReleaseDate, now),
                Date = first.ReleaseDate ?? "",
                first.Album,
                first.AlbumId,
            };
        }).ToList();
        var withYear = albums.OrderBy(a => a.Year == null);
        var sorted = order == ReleaseOrder.Oldest
            ? withYear.ThenBy(a => a.Year).ThenByDescending(a => a.Date.Length).ThenBy(a => a.Date, StringComparer.Ordinal)
            : withYear.ThenByDescending(a => a.Year).ThenByDescending(a => a.Date.Length).ThenByDescending(a => a.Date, StringComparer.Ordinal);
        // Two albums of one day stay apart
        return sorted.ThenBy(a => a.Album, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.AlbumId).SelectMany(a => a.Tracks);
    }
}
