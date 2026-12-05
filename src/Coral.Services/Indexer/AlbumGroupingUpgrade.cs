using Coral.Database;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Albums indexed before <see cref="AlbumIdentity"/> have no group key, so two artists' "Greatest Hits" may be one
/// album. Each gets the key its first track gives it (so an album that was right keeps its id, artwork and favourite),
/// and its files are marked unread: the next scan reads them again and moves each track to its own album; a favourite
/// on an album left empty follows its tracks, and empty albums and artists are deleted. Runs at startup, before any
/// scan; does nothing once every album has a key. Also albums keyed by artist ("artist:", 5a59f62 only, test servers),
/// whose untagged files are one album per folder now.
/// </summary>
public static class AlbumGroupingUpgrade
{
    /// <summary>Returns how many albums it upgraded.</summary>
    public static async Task<int> Run(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        var legacy = await context.Albums
            .Where(a => a.GroupKey == null || a.GroupKey.StartsWith("artist:"))
            .Select(a => new
            {
                a.Id,
                a.AlbumArtistTag,
                First = a.Tracks
                    .OrderBy(t => t.SortIndex)
                    .Select(t => new { t.AudioFile.FilePath })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        if (legacy.Count == 0)
            return 0;

        foreach (var album in legacy)
        {
            var groupKey = AlbumIdentity.GroupKey(album.AlbumArtistTag, album.First?.FilePath);
            var isCompilation = AlbumIdentity.IsVariousArtists(album.AlbumArtistTag);
            await context.Albums
                .Where(a => a.Id == album.Id)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.GroupKey, groupKey)
                    .SetProperty(a => a.IsCompilation, isCompilation), cancellationToken);
        }

        // Read again on the next scan, full (files differ from what was read) or incremental (all newer than LastScan)
        var albumIds = legacy.Select(a => a.Id).ToList();
        foreach (var chunk in albumIds.Chunk(500))
        {
            await context.AudioFiles
                .Where(f => context.Tracks.Any(t => t.AudioFileId == f.Id && chunk.Contains(t.AlbumId)))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue), cancellationToken);
        }
        await context.MusicLibraries
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.LastScan, DateTime.MinValue), cancellationToken);

        return legacy.Count;
    }
}
