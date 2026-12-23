using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Fixes covers saved from a picture ATL read only in part (a drive that gives files in portions, see
/// <see cref="AtlFile"/>): black, or black below the top. The saved original was encoded again, so it is a whole JPEG;
/// the embedded picture is read again, whole, and compared (<see cref="ArtworkImage.LooksCut"/>). Only a cover that
/// looks cut is replaced. Every other cover stays: one from a folder image (also when the image is gone), one from
/// another track, and one whose files can't be read. Reads music files only, never writes them.
/// </summary>
public class RepairCutCovers : IDataMigration
{
    public string Id => "2026_12_23_02_RepairCutCovers";

    public string Description => "Fix covers that are black or cut off";

    private record CoverRow(Guid Id, Guid AlbumId, string Original);
    private record TrackRow(int? Disc, int? Number, string FilePath);

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var artworkService = services.GetRequiredService<IArtworkService>();
        var logger = services.GetRequiredService<ILogger<RepairCutCovers>>();
        if (!artworkService.CanReadImages())
            return;

        // Copies Coral made: pictures from music files, and folder images. A folder image used where it lies is left
        var extracted = ApplicationConfiguration.ExtractedArtwork;
        var covers = (await context.Artworks.AsNoTracking().ToListAsync(cancellationToken))
            .Select(a => new CoverRow(a.Id, a.AlbumId, a.GetPath(ArtworkSize.Original) ?? ""))
            .Where(c => c.Original.StartsWith(extracted) && File.Exists(c.Original))
            .ToList();

        int fixedCovers = 0, skipped = 0;
        foreach (var cover in covers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await Repair(cover, context, artworkService, cancellationToken))
                    fixedCovers++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                skipped++;
                logger.LogWarning("Couldn't check the cover of {Album}: {Reason}", cover.AlbumId, ex.Message);
            }
            context.ChangeTracker.Clear();
        }

        logger.LogInformation("Checked {Count} covers: {Fixed} fixed, {Skipped} skipped",
            covers.Count, fixedCovers, skipped);
    }

    /// <summary>Replaces the cover when it looks cut; true when it did.</summary>
    private static async Task<bool> Repair(CoverRow cover, CoralDbContext context, IArtworkService artworkService,
        CancellationToken cancellationToken)
    {
        var tracks = await context.Tracks.AsNoTracking()
            .Where(t => t.AlbumId == cover.AlbumId)
            .Select(t => new TrackRow(t.DiscNumber, t.TrackNumber, t.AudioFile.FilePath))
            .ToListAsync(cancellationToken);

        // The first track, in album order, whose picture reads completely. A missing file (a drive that is offline)
        // keeps the cover
        foreach (var track in tracks
                     .OrderBy(t => t.Disc ?? 0).ThenBy(t => t.Number ?? 0).ThenBy(t => t.FilePath, StringComparer.Ordinal)
                     .Where(t => File.Exists(t.FilePath)))
        {
            var atl = await Task.Run(() => AtlFile.Read(track.FilePath), cancellationToken);
            if (AlbumArtworkSource.Picture(atl) is not { } picture)
                continue;
            bool cut;
            try
            {
                cut = await Task.Run(() => ArtworkImage.LooksCut(cover.Original, picture.PictureData), cancellationToken);
            }
            catch (InvalidDataException)
            {
                continue; // this track's picture doesn't read completely either
            }
            if (!cut)
                return false;
            return await Replace(cover, atl, context, artworkService, cancellationToken);
        }
        return false;
    }

    /// <summary>The track's picture becomes the album's cover, made as a scan makes it; the old one goes after.</summary>
    private static async Task<bool> Replace(CoverRow cover, ATL.Track track, CoralDbContext context,
        IArtworkService artworkService, CancellationToken cancellationToken)
    {
        if (await artworkService.ExtractEmbeddedArtwork(track) is not { } copy)
            return false;
        var made = await artworkService.ProcessArtworksParallel(new Dictionary<Guid, string> { [cover.AlbumId] = copy },
            cancellationToken);
        if (made.Count == 0)
            return false;

        var old = await context.Artworks.FirstAsync(a => a.Id == cover.Id, cancellationToken);
        context.Artworks.Remove(old);
        context.Artworks.Add(made[0]);
        await context.SaveChangesAsync(CancellationToken.None);
        artworkService.DeleteFiles(old);
        return true;
    }
}
