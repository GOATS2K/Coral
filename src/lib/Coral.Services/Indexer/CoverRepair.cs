using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

/// <summary>
/// Fixes covers saved from a picture ATL read only in part (a drive that gives files in portions, see
/// <see cref="AtlFile"/>): black, or black below the top. The saved original was encoded again, so it is a whole
/// JPEG; the embedded picture is read again, whole, and compared (<see cref="ArtworkImage.LooksCut"/>). Only a cover
/// that looks cut or is all black is replaced. Every other cover stays: one from a folder image (also when the image is
/// gone), one from another track, and one whose pictures can't be read. Reads music files only, never writes them.
/// <para>
/// The saved cover is looked at first: only one that is black at the bottom can be cut, and only for those is a
/// music file read.
/// </para>
/// <para>
/// An album with none of its files there (a drive that is off) keeps its cover and goes on a list in the data
/// folder, and so does every cover when the image library can't load. Each scan that ends checks the albums on the
/// list again. The scan worker and the data migrations run one at a time (scans wait for the migrations), so the
/// list has one owner.
/// </para>
/// </summary>
public class CoverRepair(CoralDbContext context, IArtworkService artworkService, ILogger logger)
{
    /// <summary>The albums whose cover still waits for its files, one album id per line.</summary>
    public static string PendingFile => Path.Join(ApplicationConfiguration.AppData, "cover-checks.txt");

    private enum Outcome { Kept, Fixed, Missing, Failed }

    // Music files opened by this check, for the log
    private int _filesRead;

    private record CoverRow(Guid Id, Guid AlbumId, string Original);
    private record TrackRow(int? Disc, int? Number, string FilePath);

    /// <summary>
    /// Checks every cover Coral copied from a file (the data migration). Without the image library nothing can be
    /// checked: then every such cover goes on the list, and the first scan that can read images checks them.
    /// </summary>
    public async Task CheckAll(CancellationToken cancellationToken)
    {
        if (artworkService.CanReadImages())
        {
            await CheckAlbums(null, cancellationToken);
            return;
        }
        var waiting = (await Covers(null, cancellationToken)).Select(c => c.AlbumId).ToHashSet();
        waiting.UnionWith(ReadPending());
        WritePending(waiting);
        logger.LogWarning("Can't check covers now. {Count} covers wait for a scan that can read images", waiting.Count);
    }

    /// <summary>
    /// Checks the albums on the list, if there is one (the end of a scan). It never fails the scan: an error (the list
    /// can't be read or written, the database) is logged, and the next scan tries again.
    /// </summary>
    public async Task CheckPending(CancellationToken cancellationToken)
    {
        try
        {
            var pending = ReadPending();
            if (pending.Count == 0 || !artworkService.CanReadImages())
                return;
            await CheckAlbums(pending, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            context.ChangeTracker.Clear();
            logger.LogWarning("Couldn't check the covers that wait: {Reason}", ex.Message);
        }
    }

    /// <summary>Copies Coral made: pictures from music files, and folder images. A folder image used where it lies is left.</summary>
    private async Task<List<CoverRow>> Covers(HashSet<Guid>? only, CancellationToken cancellationToken)
    {
        var extracted = ApplicationConfiguration.ExtractedArtwork;
        var query = context.Artworks.AsNoTracking();
        if (only != null)
            query = query.Where(a => only.Contains(a.AlbumId));
        var artworks = await query.ToListAsync(cancellationToken);
        return artworks
            .Select(a => new CoverRow(a.Id, a.AlbumId, a.GetPath(ArtworkSize.Original) ?? ""))
            .Where(c => c.Original.StartsWith(extracted) && File.Exists(c.Original))
            .ToList();
    }

    private async Task CheckAlbums(HashSet<Guid>? only, CancellationToken cancellationToken)
    {
        var covers = await Covers(only, cancellationToken);

        // Albums on the list stay there only while their files are missing; one that is gone leaves it
        var missing = new HashSet<Guid>();
        int fixedCovers = 0, failed = 0;
        foreach (var cover in covers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (await CheckCover(cover, cancellationToken))
            {
                case Outcome.Fixed: fixedCovers++; break;
                case Outcome.Missing: missing.Add(cover.AlbumId); break;
                case Outcome.Failed: failed++; break;
            }
            context.ChangeTracker.Clear();
        }

        // An earlier run's list, should one be left: its albums that weren't checked now stay on it
        if (only == null)
            missing.UnionWith(ReadPending().Where(id => covers.All(c => c.AlbumId != id)));
        WritePending(missing);
        logger.LogInformation(
            "Checked {Count} covers: {Fixed} fixed, {Skipped} skipped, {Missing} wait for their files. Read {Files} music files.",
            covers.Count, fixedCovers, failed, missing.Count, _filesRead);
    }

    private async Task<Outcome> CheckCover(CoverRow cover, CancellationToken cancellationToken)
    {
        try
        {
            return await Repair(cover, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Couldn't check the cover of {Album}: {Reason}", cover.AlbumId, ex.Message);
            return Outcome.Failed;
        }
    }

    /// <summary>Replaces the cover when it looks cut or is all black.</summary>
    private async Task<Outcome> Repair(CoverRow cover, CancellationToken cancellationToken)
    {
        // Only a cover that is black at the bottom can be cut. Every other cover is done here, without the music
        // drive, which may be slow (network) or off
        if (!await Task.Run(() => ArtworkImage.BlackAtBottom(cover.Original), cancellationToken))
            return Outcome.Kept;
        // A cover the user chose in Coral is no copy of a file's picture
        if (await Tagging.CoverRows.Decide(context, cover.AlbumId))
            return Outcome.Kept;

        var tracks = (await context.Tracks.AsNoTracking()
                .Where(t => t.AlbumId == cover.AlbumId)
                .Select(t => new TrackRow(t.DiscNumber, t.TrackNumber, t.AudioFile.FilePath))
                .ToListAsync(cancellationToken))
            .OrderBy(t => t.Disc ?? 0).ThenBy(t => t.Number ?? 0).ThenBy(t => t.FilePath, StringComparer.Ordinal)
            .Where(t => File.Exists(t.FilePath))
            .ToList();
        if (tracks.Count == 0)
            return Outcome.Missing;

        // The first track, in album order, whose picture reads completely
        foreach (var track in tracks)
        {
            _filesRead++;
            var atl = await Task.Run(() => AtlFile.Read(track.FilePath), cancellationToken);
            if (AlbumArtworkSource.Picture(atl) is not { } picture)
                continue;
            bool cut;
            try
            {
                // An all-black cover can also be a copy of a black folder image, of any size
                cut = await Task.Run(() => ArtworkImage.LooksCut(cover.Original, picture.PictureData)
                                           || ArtworkImage.AllBlack(cover.Original), cancellationToken);
            }
            catch (InvalidDataException)
            {
                continue; // this track's picture doesn't read completely either
            }
            return cut ? await Replace(cover, atl, cancellationToken) : Outcome.Kept;
        }
        return Outcome.Kept;
    }

    /// <summary>The track's picture becomes the album's cover, made as a scan makes it; the old one goes after.</summary>
    private async Task<Outcome> Replace(CoverRow cover, ATL.Track track, CancellationToken cancellationToken)
    {
        if (await artworkService.ExtractEmbeddedArtwork(track) is not { } copy)
            return Outcome.Failed;
        var made = await artworkService.ProcessArtworksParallel(new Dictionary<Guid, string> { [cover.AlbumId] = copy },
            cancellationToken);
        if (made.Count == 0)
            return Outcome.Failed;

        var old = await context.Artworks.FirstAsync(a => a.Id == cover.Id, CancellationToken.None);
        context.Artworks.Remove(old);
        context.Artworks.Add(made[0]);
        await context.SaveChangesAsync(CancellationToken.None);
        artworkService.DeleteFiles(old);
        logger.LogInformation("Fixed the cover of {Album} from {File}", cover.AlbumId, track.Path);
        return Outcome.Fixed;
    }

    private static HashSet<Guid> ReadPending()
    {
        if (!File.Exists(PendingFile))
            return [];
        return File.ReadAllLines(PendingFile)
            .Select(line => Guid.TryParse(line, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToHashSet();
    }

    private static void WritePending(HashSet<Guid> albums)
    {
        if (albums.Count == 0)
        {
            File.Delete(PendingFile);
            return;
        }
        File.WriteAllLines(PendingFile, albums.Select(id => id.ToString()).Order());
    }
}
