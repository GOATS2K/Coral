using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Sharing;

/// <summary>Keeps each link on the album it was made for when new tags give that album another id.</summary>
public static class SharedLinkAlbums
{
    /// <summary>
    /// After albums changed. A link whose album is empty moves to the album that has more than half of its tracks now,
    /// only when that album has no other tracks. Else it ends: the admin never shared the rest. With fewer of its tracks
    /// in one place the album's files are gone, and the link waits for them.
    /// </summary>
    public static async Task Follow(CoralDbContext context)
    {
        // Disabled ones too: their Undo can still come
        foreach (var link in await context.SharedLinks.Where(l => l.EndsAt == null || l.EndsAt > DateTime.UtcNow).ToListAsync())
        {
            var now = await context.Tracks.Where(t => t.AlbumId == link.AlbumId).Select(t => t.Id).ToListAsync();
            if (now.Count == 0)
            {
                var target = await context.Tracks.Where(t => EF.Parameter(link.TrackIds).Contains(t.Id))
                    .GroupBy(t => t.AlbumId)
                    .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                    .Select(g => (Guid?)g.Key)
                    .FirstOrDefaultAsync();
                if (target is not { } albumId)
                    continue;
                now = await context.Tracks.Where(t => t.AlbumId == albumId).Select(t => t.Id).ToListAsync();
                if (now.Intersect(link.TrackIds).Count() * 2 <= link.TrackIds.Count)
                    continue;
                // An Unknown Album gets other loose files later
                if (now.Except(link.TrackIds).Any()
                    || UnknownAlbum.Is(await context.Albums.Where(a => a.Id == albumId).Select(a => a.GroupKey).SingleAsync()))
                {
                    link.EndsAt = DateTime.UtcNow;
                    continue;
                }
                link.AlbumId = albumId;
            }
            if (now.Except(link.TrackIds).Any())
                link.TrackIds = link.TrackIds.Union(now).ToList();
        }
        await context.SaveChangesAsync();
    }
}
