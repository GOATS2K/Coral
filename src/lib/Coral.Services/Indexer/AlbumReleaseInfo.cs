using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Sets each album's label, catalog number, UPC and release date from its saved tracks' own tags (ReleaseTags). For
/// each, the value most tracks have wins, and a tie goes to the smallest (ordinal). So it follows the files: a tag
/// changed or removed in a file changes the album at the next scan, and the order a scan reads the files in never
/// decides. Run after every scan, as <see cref="AlbumTypes"/>.
/// </summary>
public static class AlbumReleaseInfo
{
    private const int UpdateChunkSize = 500;

    private record Values(Guid? LabelId, string? CatalogNumber, string? Upc, string? ReleaseDate);

    private record TrackValues(Guid AlbumId, Guid? LabelId, string? LabelName, string? CatalogNumber, string? Upc, string? ReleaseDate);

    private record AlbumValues(Guid Id, int? ReleaseYear, Values Current);

    private record Change(Guid Id, Values Values);

    /// <summary>Updates the albums whose values are out of date. Returns the ids of those that changed.</summary>
    /// <param name="albumIds">Only these albums (a scan's batch); null: every album.</param>
    public static async Task<IReadOnlyCollection<Guid>> Refresh(CoralDbContext context, CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? albumIds = null)
    {
        var albums = await context.Albums.AsNoTracking()
            .Where(a => albumIds == null || albumIds.Contains(a.Id))
            .Select(a => new AlbumValues(a.Id, a.ReleaseYear, new Values(a.LabelId, a.CatalogNumber, a.Upc, a.ReleaseDate)))
            .ToListAsync(cancellationToken);
        var tracks = (await context.Tracks.AsNoTracking()
                .Where(t => albumIds == null || albumIds.Contains(t.AlbumId))
                .Select(t => new TrackValues(t.AlbumId, t.OwnLabelId,
                    context.RecordLabels.Where(l => l.Id == t.OwnLabelId).Select(l => l.Name).FirstOrDefault(),
                    t.OwnCatalogNumber, t.OwnUpc, t.OwnReleaseDate))
                .ToListAsync(cancellationToken))
            .ToLookup(t => t.AlbumId);

        var changed = new List<Change>();
        foreach (var album in albums)
        {
            var own = tracks[album.Id].ToList();
            // An album without tracks is deleted after the scan
            if (own.Count == 0)
                continue;
            var values = Of(own, album.ReleaseYear);
            if (values != album.Current)
                changed.Add(new Change(album.Id, values));
        }

        foreach (var byValues in changed.GroupBy(c => c.Values))
        {
            var v = byValues.Key;
            foreach (var chunk in byValues.Select(c => c.Id).Chunk(UpdateChunkSize))
            {
                await context.Albums
                    .Where(a => chunk.Contains(a.Id))
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(a => a.LabelId, v.LabelId)
                        .SetProperty(a => a.CatalogNumber, v.CatalogNumber)
                        .SetProperty(a => a.Upc, v.Upc)
                        .SetProperty(a => a.ReleaseDate, v.ReleaseDate), cancellationToken);
            }
        }

        return changed.Select(c => c.Id).ToList();
    }

    private static Values Of(List<TrackValues> tracks, int? releaseYear)
    {
        // A label by its name, so two labels of one name can't split the vote
        var label = MostCommon(tracks.Select(t => t.LabelName));
        return new Values(
            label == null ? null : tracks.Where(t => t.LabelName == label).Select(t => t.LabelId).Min(),
            MostCommon(tracks.Select(t => t.CatalogNumber)),
            MostCommon(tracks.Select(t => t.Upc)),
            Date(tracks.Select(t => t.ReleaseDate), releaseYear));
    }

    /// <summary>The value most of them have; on a tie the smallest; null when none has one.</summary>
    private static string? MostCommon(IEnumerable<string?> values) => values
        .Where(v => v != null)
        .GroupBy(v => v!, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count())
        .ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Key)
        .FirstOrDefault();

    /// <summary>
    /// The album's date: of the tracks' dates in its year, the most precise ones win ("2021-05-14", then "2021-05",
    /// then "2021"), then the most common of those, then the earliest. With none in its year: the year alone. An album
    /// without a year (ATL read none, for a date that can't exist) takes the tracks' dates the same way.
    /// </summary>
    internal static string? Date(IEnumerable<string?> trackDates, int? releaseYear)
    {
        var year = releaseYear is > 0 ? releaseYear.Value.ToString("D4") : null;
        var dates = trackDates
            .Where(d => d != null && (year == null || d.StartsWith(year, StringComparison.Ordinal)))
            .ToList();
        if (dates.Count == 0)
            return year;
        var longest = dates.Max(d => d!.Length);
        return MostCommon(dates.Where(d => d!.Length == longest));
    }
}
