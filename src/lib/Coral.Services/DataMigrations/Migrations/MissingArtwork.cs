using Coral.Database;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations.Migrations;

/// <summary>
/// Gives albums without artwork the art a scan would have picked: the folder image when the folder holds only that
/// album, else the picture embedded in its first track. Scans skip art when the image library can't load (Linux
/// without fontconfig) and don't read unchanged files again once it can; the artwork service then deletes this
/// migration's record, so it runs again on the next start. Fails (not recorded) only while images can't be read at all;
/// a track it can't reach (an offline share, a deleted file) is skipped, and its album gets art from the next scan
/// that reads it.
/// </summary>
public class MissingArtwork : IDataMigration
{
    public const string MigrationId = "2026_12_06_01_MissingArtwork";

    public string Id => MigrationId;
    public string Description => "Albums without artwork get their folder image or their first track's embedded picture";

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var artworkService = services.GetRequiredService<IArtworkService>();
        var logger = services.GetRequiredService<ILogger<MissingArtwork>>();
        if (!artworkService.CanReadImages())
            throw new DataMigrationException(ArtworkImage.Unavailable ?? "Cover art is off");

        var bare = await context.Albums
            .Where(a => !context.Artworks.Any(w => w.AlbumId == a.Id))
            .Select(a => new
            {
                a.Id,
                FirstTrack = a.Tracks.OrderBy(t => t.SortIndex).Select(t => t.AudioFile.FilePath).FirstOrDefault(),
            })
            .Where(a => a.FirstTrack != null)
            .ToListAsync(cancellationToken);

        var images = new Dictionary<Guid, string>();
        var unreachable = 0;
        foreach (var album in bare)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var trackPath = album.FirstTrack!;
            if (!File.Exists(trackPath))
            {
                unreachable++;
                continue;
            }
            try
            {
                string? source;
                if (IndexerService.AlbumFolderImage(trackPath) is { } folderImage
                    && await FolderHoldsOnly(context, Path.GetDirectoryName(trackPath)!, album.Id, cancellationToken))
                {
                    source = await artworkService.CopyFolderArtwork(folderImage);
                }
                else
                {
                    var track = new ATL.Track(trackPath);
                    source = AlbumArtworkSource.Picture(track) == null ? null : await artworkService.ExtractEmbeddedArtwork(track);
                }
                if (source != null)
                    images[album.Id] = source;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                unreachable++;
                logger.LogWarning("Couldn't read the artwork of {Track}: {Reason}", trackPath, ex.Message);
            }
        }
        if (unreachable > 0)
            logger.LogWarning("{Count} albums without artwork were skipped: their first track couldn't be read; the next scan that reads it picks their art",
                unreachable);

        var artworks = await artworkService.ProcessArtworksParallel(images);
        context.Artworks.AddRange(artworks);
        await context.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Gave {Count} of {Bare} albums without artwork their art", artworks.Count, bare.Count);
    }

    /// <summary>Whether every indexed file directly in the folder belongs to the album (the indexer's album folder).</summary>
    private static async Task<bool> FolderHoldsOnly(CoralDbContext context, string directory, Guid albumId,
        CancellationToken cancellationToken)
    {
        var prefix = directory.EndsWith(Path.DirectorySeparatorChar) ? directory : directory + Path.DirectorySeparatorChar;
        var inFolder = await context.Tracks
            .Where(t => t.AudioFile.FilePath.StartsWith(prefix))
            .Select(t => new { t.AlbumId, t.AudioFile.FilePath })
            .ToListAsync(cancellationToken);
        return inFolder
            .Where(t => Path.GetDirectoryName(t.FilePath) == directory)
            .All(t => t.AlbumId == albumId);
    }
}
