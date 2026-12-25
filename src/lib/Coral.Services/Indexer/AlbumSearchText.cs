using System.Text;
using Coral.Database;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>What search matches an album by: its name, artists, year, genre, label, catalog number and UPC.</summary>
public static class AlbumSearchText
{
    public static string Build(
        string albumName,
        IEnumerable<string> artistNames,
        int? releaseYear,
        string? genreName,
        string? labelName,
        string? catalogNumber,
        string? upc)
    {
        var sb = new StringBuilder();
        sb.Append(albumName);
        foreach (var artist in artistNames)
        {
            sb.Append(' ').Append(artist);
        }
        if (releaseYear.HasValue) sb.Append(' ').Append(releaseYear.Value);
        if (!string.IsNullOrEmpty(genreName)) sb.Append(' ').Append(genreName);
        if (!string.IsNullOrEmpty(labelName)) sb.Append(' ').Append(labelName);
        if (!string.IsNullOrEmpty(catalogNumber)) sb.Append(' ').Append(catalogNumber);
        if (!string.IsNullOrEmpty(upc)) sb.Append(' ').Append(upc);

        // Store both original (for exact match) and normalized (for diacritics-insensitive match)
        var original = sb.ToString().ToLowerInvariant();
        var normalized = original.RemoveDiacritics();
        return original == normalized ? original : $"{original} {normalized}";
    }

    /// <summary>
    /// Writes these albums' search text again from their saved credits (in order) and their first track's genre.
    /// After their tracks changed album (AlbumJoins), once the credits are set (AlbumCredits), and after a scan
    /// (null: every album).
    /// </summary>
    public static async Task Refresh(CoralDbContext context, IReadOnlyCollection<Guid>? albumIds, CancellationToken cancellationToken)
    {
        if (albumIds is { Count: 0 })
            return;
        var albums = await context.Albums.AsNoTracking()
            .Where(a => albumIds == null || albumIds.Contains(a.Id))
            .Select(a => new
            {
                a.Id, a.Name, a.ReleaseYear, a.CatalogNumber, a.Upc, a.SearchText,
                Label = a.Label != null ? a.Label.Name : null,
                Artists = a.ArtistLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.ArtistWithRole.Artist.Name).ToList(),
                Genre = a.Tracks.OrderBy(t => t.SortIndex).ThenBy(t => t.Id)
                    .Select(t => t.Genre != null ? t.Genre.Name : null).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var changes = new List<SearchTextChange>();
        foreach (var album in albums)
        {
            var text = Build(album.Name, album.Artists.Distinct(), album.ReleaseYear, album.Genre, album.Label, album.CatalogNumber, album.Upc);
            if (text != album.SearchText)
                changes.Add(new SearchTextChange(album.Id, text));
        }
        await SearchIndex.Write(context, changes, change => context.Albums.Where(a => a.Id == change.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.SearchText, change.Text), cancellationToken), cancellationToken);
    }
}
