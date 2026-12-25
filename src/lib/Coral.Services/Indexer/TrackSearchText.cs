using System.Text;
using Coral.Database;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// What search matches a track by: its title, artists, album, year, genres, ISRC, and the label, catalog number and
/// UPC of its own tags.
/// </summary>
public static class TrackSearchText
{
    public static string Build(
        string title,
        IEnumerable<string> artistNames,
        string albumName,
        int? releaseYear,
        string? genreNames,
        string? labelName,
        string? catalogNumber,
        string? upc,
        string? isrc)
    {
        var sb = new StringBuilder();
        sb.Append(title);
        foreach (var artist in artistNames)
        {
            sb.Append(' ').Append(artist);
        }
        sb.Append(' ').Append(albumName);
        if (releaseYear.HasValue) sb.Append(' ').Append(releaseYear.Value);
        if (!string.IsNullOrEmpty(genreNames)) sb.Append(' ').Append(genreNames);
        if (!string.IsNullOrEmpty(labelName)) sb.Append(' ').Append(labelName);
        if (!string.IsNullOrEmpty(catalogNumber)) sb.Append(' ').Append(catalogNumber);
        if (!string.IsNullOrEmpty(upc)) sb.Append(' ').Append(upc);
        if (!string.IsNullOrEmpty(isrc)) sb.Append(' ').Append(isrc);

        // Store both original (for exact match) and normalized (for diacritics-insensitive match)
        var original = sb.ToString().ToLowerInvariant();
        var normalized = original.RemoveDiacritics();
        return original == normalized ? original : $"{original} {normalized}";
    }

    private const int BatchSize = 500;

    /// <summary>
    /// Writes these tracks' search text again from what the database holds, in one transaction. Returns how many changed.
    /// </summary>
    public static async Task<int> Refresh(CoralDbContext context, IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken)
    {
        var changes = new List<SearchTextChange>();
        foreach (var batch in trackIds.Chunk(BatchSize))
            changes.AddRange(await Changes(context, batch, cancellationToken));
        await SearchIndex.Write(context, changes, change => context.Tracks.Where(t => t.Id == change.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, change.Text), cancellationToken), cancellationToken);
        return changes.Count;
    }

    /// <summary>The tracks whose search text is out of date, from what the database holds.</summary>
    private static async Task<List<SearchTextChange>> Changes(CoralDbContext context, IReadOnlyCollection<Guid> trackIds,
        CancellationToken cancellationToken)
    {
        var tracks = await context.Tracks.AsNoTracking()
            .Where(t => trackIds.Contains(t.Id))
            .Select(t => new
            {
                t.Id, t.Title, t.Isrc, t.SearchText, t.OwnCatalogNumber, t.OwnUpc,
                Label = context.RecordLabels.Where(l => l.Id == t.OwnLabelId).Select(l => l.Name).FirstOrDefault(),
                Album = t.Album.Name, t.Album.ReleaseYear,
                Artists = t.ArtistLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.ArtistWithRole.Artist.Name).ToList(),
                Genres = t.GenreLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.Genre.Name).ToList(),
            })
            .ToListAsync(cancellationToken);
        var changes = new List<SearchTextChange>();
        foreach (var track in tracks)
        {
            var text = Build(track.Title, track.Artists, track.Album, track.ReleaseYear,
                track.Genres.Count > 0 ? string.Join(' ', track.Genres) : null,
                track.Label, track.OwnCatalogNumber, track.OwnUpc, track.Isrc);
            if (text != track.SearchText)
                changes.Add(new SearchTextChange(track.Id, text));
        }
        return changes;
    }
}
