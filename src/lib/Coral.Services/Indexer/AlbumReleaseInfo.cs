using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Sets each album's label, catalog number, UPC and release date from its saved tracks' own tags (ReleaseTags). For
/// each, the value most tracks have wins, and a tie goes to the smallest (ordinal). So it follows the files: a tag
/// changed or removed in a file changes the album at the next scan, and the order a scan reads the files in never
/// decides. A folder album (no file has an album tag) takes a value only when most of its tracks have it, so one file
/// never decides for a folder of loose files. Run after every scan, as <see cref="AlbumTypes"/>.
/// </summary>
public static class AlbumReleaseInfo
{
    private const int UpdateChunkSize = 500;

    private record Values(Guid? LabelId, string? CatalogNumber, string? Upc, string? ReleaseDate);

    private record TrackValues(Guid AlbumId, Guid? LabelId, string? LabelName, string? CatalogNumber, string? Upc,
        string? ReleaseDate, bool? AlbumTagged, string FilePath);

    private record AlbumValues(Guid Id, string Name, int? ReleaseYear, Values Current);

    private record Change(Guid Id, Values Values);

    /// <summary>Updates the albums whose values are out of date. Returns the ids of those that changed.</summary>
    /// <param name="albumIds">Only these albums (a scan's batch); null: every album.</param>
    public static async Task<IReadOnlyCollection<Guid>> Refresh(CoralDbContext context, CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? albumIds = null)
    {
        var albums = await context.Albums.AsNoTracking()
            .Where(a => albumIds == null || albumIds.Contains(a.Id))
            .Select(a => new AlbumValues(a.Id, a.Name, a.ReleaseYear, new Values(a.LabelId, a.CatalogNumber, a.Upc, a.ReleaseDate)))
            .ToListAsync(cancellationToken);
        var tracks = (await context.Tracks.AsNoTracking()
                .Where(t => albumIds == null || albumIds.Contains(t.AlbumId))
                .Select(t => new TrackValues(t.AlbumId, t.OwnLabelId,
                    context.RecordLabels.Where(l => l.Id == t.OwnLabelId).Select(l => l.Name).FirstOrDefault(),
                    t.OwnCatalogNumber, t.OwnUpc, t.OwnReleaseDate, t.OwnAlbumTagged, t.AudioFile.FilePath))
                .ToListAsync(cancellationToken))
            .ToLookup(t => t.AlbumId);

        var changed = new List<Change>();
        foreach (var album in albums)
        {
            var own = tracks[album.Id].ToList();
            // An album without tracks is deleted after the scan
            if (own.Count == 0)
                continue;
            var values = Of(own, album.ReleaseYear, FolderAlbum(own, album.Name));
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

    /// <summary>
    /// No track has an album tag. A track stored before OwnAlbumTagged was kept counts as untagged when its album is
    /// named after its folder, as a folder album is.
    /// </summary>
    private static bool FolderAlbum(List<TrackValues> tracks, string albumName) => tracks.All(t =>
        !(t.AlbumTagged ?? albumName != Path.GetFileName(Path.GetDirectoryName(t.FilePath))));

    private static Values Of(List<TrackValues> tracks, int? releaseYear, bool folderAlbum)
    {
        // A folder album takes a value only when most of its tracks have it
        var most = folderAlbum ? tracks.Count : (int?)null;
        // A label by its name, so two labels of one name can't split the vote
        var label = MostCommon(tracks.Select(t => t.LabelName), most);
        return new Values(
            label == null ? null : tracks.Where(t => t.LabelName == label).Select(t => t.LabelId).Min(),
            MostCommon(tracks.Select(t => t.CatalogNumber), most),
            MostCommon(tracks.Select(t => t.Upc), most),
            Date(tracks.Select(t => t.ReleaseDate).ToList(), releaseYear, folderAlbum));
    }

    /// <summary>
    /// The value most of them have; on a tie the smallest; null when none has one. With <paramref name="mostOf"/>,
    /// only a value more than half of that many have.
    /// </summary>
    private static string? MostCommon(IEnumerable<string?> values, int? mostOf = null) => values
        .Where(v => v != null)
        .GroupBy(v => v!, StringComparer.Ordinal)
        .Where(g => mostOf == null || g.Count() * 2 > mostOf)
        .OrderByDescending(g => g.Count())
        .ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Key)
        .FirstOrDefault();

    /// <summary>
    /// The album's date: of the tracks' dates in its year, the most precise ones win ("2021-05-14", then "2021-05",
    /// then "2021"), then the most common of those, then the earliest. With none in its year: the year alone. An album
    /// without a year (ATL read none, for a date that can't exist) takes the year most of its tracks have a date of,
    /// and none when fewer than half have one. A folder album takes the date most of its tracks have, else the year.
    /// </summary>
    internal static string? Date(IReadOnlyCollection<string?> trackDates, int? releaseYear, bool folderAlbum = false)
    {
        var year = releaseYear is > 0
            ? releaseYear.Value.ToString("D4")
            : MostCommon(trackDates.Select(d => d?[..4]), trackDates.Count);
        if (year == null)
            return null;
        var dates = trackDates.Where(d => d != null && d.StartsWith(year, StringComparison.Ordinal)).ToList();
        if (dates.Count == 0)
            return year;
        if (folderAlbum)
            return MostCommon(dates, trackDates.Count) ?? year;
        var longest = dates.Max(d => d!.Length);
        return MostCommon(dates.Where(d => d!.Length == longest));
    }
}
