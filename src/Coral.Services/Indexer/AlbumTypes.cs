using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Sets each album's type (single, EP, mini album, album, compilation) from what the database holds for it: its
/// track count and how many different main artists its tracks credit. An album with more than 4 is a compilation,
/// which the apps show as "Various artists".
///
/// Run after every scan rather than while indexing a folder: an album's tracks can come from several folders, or be
/// indexed one by one when a folder's album tags differ (those albums used to get no type at all).
/// </summary>
public static class AlbumTypes
{
    private const int UpdateChunkSize = 500;

    private record AlbumTypeChange(Guid Id, AlbumType Type);

    /// <summary>Updates every album whose type is out of date. Returns how many changed.</summary>
    public static async Task<int> Refresh(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        var counts = await context.Albums
            .Select(a => new
            {
                a.Id,
                a.Type,
                TrackCount = a.Tracks.Count,
                MainArtistCount = a.Tracks
                    .SelectMany(t => t.Artists)
                    .Where(r => r.Role == ArtistRole.Main)
                    .Select(r => r.ArtistId)
                    .Distinct()
                    .Count(),
            })
            .Where(a => a.TrackCount > 0)
            .ToListAsync(cancellationToken);

        var changes = counts
            .Select(a => new { a.Type, Change = new AlbumTypeChange(a.Id, AlbumTypeHelper.GetAlbumType(a.MainArtistCount, a.TrackCount)) })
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
