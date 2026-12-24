using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Sets each album's type (single, EP, mini album, album, compilation) from what the database holds for it: its
/// track count and its main artists (see <see cref="AlbumCredits"/>, run first). A compilation by its tags is one;
/// so is an album by Various Artists (AlbumCredits makes an album without an album artist tag and with more than 4
/// track artists one), or with more than 4 main artists.
///
/// Run after every scan rather than while indexing a folder: an album's tracks can come from several folders, or be
/// indexed one by one when a folder's album tags differ (those albums used to get no type at all).
/// </summary>
public static class AlbumTypes
{
    private const int UpdateChunkSize = 500;

    private record AlbumTypeChange(Guid Id, AlbumType Type);

    /// <summary>Updates every album whose type is out of date. Returns how many changed.</summary>
    /// <param name="albumIds">Only these albums (a scan's batch); null: every album.</param>
    public static async Task<int> Refresh(CoralDbContext context, CancellationToken cancellationToken = default,
        IReadOnlyCollection<Guid>? albumIds = null)
    {
        var counts = await context.Albums
            .Where(a => albumIds == null || albumIds.Contains(a.Id))
            .Select(a => new
            {
                a.Id,
                a.Type,
                TrackCount = a.Tracks.Count,
                IsCompilation = a.IsCompilation || a.ArtistLinks.Any(l =>
                    l.ArtistWithRole.Role == ArtistRole.Main && l.ArtistWithRole.Artist.Name == AlbumIdentity.VariousArtists),
                // An Unknown Album is by one artist tag, however many artists that names: never a compilation
                MainArtistCount = a.GroupKey != null && a.GroupKey.StartsWith(UnknownAlbum.KeyPrefix)
                    ? 1
                    : a.ArtistLinks.Count(l => l.ArtistWithRole.Role == ArtistRole.Main),
            })
            .Where(a => a.TrackCount > 0)
            .ToListAsync(cancellationToken);

        var changes = counts
            .Select(a => new { a.Type, Change = new AlbumTypeChange(a.Id, a.IsCompilation ? AlbumType.Compilation : AlbumTypeHelper.GetAlbumType(a.MainArtistCount, a.TrackCount)) })
            .Where(a => a.Type != a.Change.Type)
            .Select(a => a.Change)
            .ToList();

        foreach (var byType in changes.GroupBy(c => c.Type))
        {
            AlbumType? type = byType.Key;
            foreach (var chunk in byType.Select(c => c.Id).Chunk(UpdateChunkSize))
            {
                await context.Albums
                    .Where(a => chunk.Contains(a.Id))
                    .ExecuteUpdateAsync(set => set.SetProperty(a => a.Type, type), cancellationToken);
            }
        }

        return changes.Count;
    }
}
