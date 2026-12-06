using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IArtworkRepair
{
    /// <summary>Re-picks the artwork of every album using an image from a mixed music folder. Returns how many.</summary>
    Task<int> Run(CancellationToken cancellationToken);
}

/// <summary>
/// Before AlbumArtworkSource, an album took the first image in its folder and ignored its tracks' own art, so every
/// album in a mixed folder (Downloads) showed the same stray cover.jpg; and its original size pointed at that file in
/// the music folder, a 500 once it moved. An album whose artwork comes from a folder holding other albums too is
/// picked again: its tracks' own art, else no artwork. A folder holding only that album keeps its image (the user's
/// choice: a folder image wins in an album folder), but its original size is copied into the data directory, as new
/// picks are, so it survives the music folder's file being renamed. A folder of one release split by album artist
/// counts as each piece's album folder, and a piece left without artwork gets the folder's image.
/// Once done, later runs find nothing to do.
/// </summary>
public class ArtworkRepair : IArtworkRepair
{
    private readonly CoralDbContext _context;
    private readonly IArtworkService _artworkService;
    private readonly ILogger<ArtworkRepair> _logger;

    public ArtworkRepair(CoralDbContext context, IArtworkService artworkService, ILogger<ArtworkRepair> logger)
    {
        _context = context;
        _artworkService = artworkService;
        _logger = logger;
    }

    public async Task<int> Run(CancellationToken cancellationToken)
    {
        // A repair replaces artwork; without the image library it would only remove it
        if (!_artworkService.CanReadImages())
            return 0;
        var dataDirectory = ApplicationConfiguration.AppData;
        var stale = new List<Artwork>();
        var copied = 0;
        foreach (var artwork in (await _context.Artworks.AsNoTracking().ToListAsync(cancellationToken))
                 .Where(a => a.GetPath(ArtworkSize.Original) is { } original && !original.StartsWith(dataDirectory)))
        {
            var original = artwork.GetPath(ArtworkSize.Original)!;
            if (!await FolderHoldsOnlyAlbum(Path.GetDirectoryName(original)!, artwork.AlbumId, cancellationToken))
                stale.Add(artwork);
            else if (File.Exists(original))
            {
                await CopyOriginal(artwork.Id, original, cancellationToken);
                copied++;
            }
        }
        if (copied > 0)
            _logger.LogInformation("Copied the folder image of {Count} albums into the data directory", copied);
        var given = await GiveFolderImages(cancellationToken);
        if (stale.Count == 0)
            return given;

        _logger.LogInformation("Picking the artwork of {Count} albums again", stale.Count);
        var repaired = 0;
        foreach (var artwork in stale)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await Repair(artwork, cancellationToken);
                repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Couldn't pick the artwork of album {AlbumId} again", artwork.AlbumId);
            }
        }
        return repaired + given;
    }

    /// <summary>
    /// Albums without artwork whose folder is their release's (one album name in it) and holds an image get that
    /// image: the pieces a release was split into by album artist, which the first regrouping left bare. Others get
    /// the picture embedded in their first track, if it has one: art a scan couldn't read then (the image library
    /// missing, as on Linux without fontconfig) is filled in once it can, without the file having to change.
    /// </summary>
    private async Task<int> GiveFolderImages(CancellationToken cancellationToken)
    {
        var bare = await _context.Albums
            .Where(a => !_context.Artworks.Any(w => w.AlbumId == a.Id))
            .Select(a => new { a.Id, FirstTrack = a.Tracks.OrderBy(t => t.SortIndex).Select(t => t.AudioFile.FilePath).FirstOrDefault() })
            .Where(a => a.FirstTrack != null)
            .ToListAsync(cancellationToken);

        var images = new Dictionary<Guid, string>();
        foreach (var album in bare)
        {
            if (IndexerService.AlbumFolderImage(album.FirstTrack!) is { } image
                && await FolderIsOneRelease(Path.GetDirectoryName(album.FirstTrack!)!, cancellationToken))
            {
                try
                {
                    images[album.Id] = await _artworkService.CopyFolderArtwork(image);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Couldn't copy the folder image {Image} for album {AlbumId}", image, album.Id);
                }
                continue;
            }
            if (await EmbeddedPicture(album.FirstTrack!) is { } extracted)
                images[album.Id] = extracted;
        }
        if (images.Count == 0)
            return 0;

        var artworks = await _artworkService.ProcessArtworksParallel(images);
        _context.Artworks.AddRange(artworks);
        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Gave {Count} albums without artwork the image in their release's folder", artworks.Count);
        return artworks.Count;
    }

    /// <summary>The track's embedded picture as a JPEG in the data directory, or null (no file, no picture, unreadable).</summary>
    private async Task<string?> EmbeddedPicture(string trackPath)
    {
        if (!File.Exists(trackPath))
            return null;
        try
        {
            var track = new ATL.Track(trackPath);
            return AlbumArtworkSource.Picture(track) == null ? null : await _artworkService.ExtractEmbeddedArtwork(track);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Couldn't read the tags of {Track}: {Reason}", trackPath, ex.Message);
            return null;
        }
    }

    private async Task Repair(Artwork artwork, CancellationToken cancellationToken)
    {
        var trackPaths = await _context.Tracks
            .Where(t => t.AlbumId == artwork.AlbumId)
            .OrderBy(t => t.SortIndex)
            .Select(t => t.AudioFile.FilePath)
            .ToListAsync(cancellationToken);

        string? source = null;
        // The tracks' own art, read one file at a time until one has a picture
        foreach (var path in trackPaths.Where(File.Exists))
        {
            var track = new ATL.Track(path);
            if (AlbumArtworkSource.Picture(track) == null)
                continue;
            source = await _artworkService.ExtractEmbeddedArtwork(track);
            break;
        }

        var folderImage = artwork.GetPath(ArtworkSize.Original)!;

        // A scan running alongside (startup's) may have picked the album's artwork again already
        var tracked = await _context.Artworks.FirstOrDefaultAsync(a => a.Id == artwork.Id, cancellationToken);
        if (tracked == null)
            return;
        await _artworkService.DeleteArtwork(tracked);
        if (source == null)
        {
            _logger.LogInformation("Album {AlbumId} has no artwork of its own; removed {Image}", artwork.AlbumId, folderImage);
            return;
        }

        var replacement = (await _artworkService.ProcessArtworksParallel(new() { [artwork.AlbumId] = source })).SingleOrDefault();
        if (replacement == null)
            return;
        _context.Artworks.Add(replacement);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Points the artwork's original size at a copy of the image in the data directory; the same picture.</summary>
    private async Task CopyOriginal(Guid artworkId, string image, CancellationToken cancellationToken)
    {
        var copy = await _artworkService.CopyFolderArtwork(image);
        var artwork = await _context.Artworks.FirstAsync(a => a.Id == artworkId, cancellationToken);
        // A new list, so the JSON column is written
        artwork.Paths = artwork.Paths
            .Select(p => p.Size == ArtworkSize.Original
                ? new ArtworkPath { Size = p.Size, Width = p.Width, Height = p.Height, Path = copy }
                : p)
            .ToList();
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Whether every indexed file in the folder belongs to the album, or to pieces of its release (one album
    /// name), so a real album folder, not Downloads. A folder with no indexed files (cover in the parent of CD1, CD2)
    /// counts as the album's.</summary>
    private async Task<bool> FolderHoldsOnlyAlbum(string directory, Guid albumId, CancellationToken cancellationToken)
    {
        var tracks = await TracksInFolder(directory, cancellationToken);
        return tracks.Count == 0
               || (tracks.Any(t => t.AlbumId == albumId) && OneRelease(directory, tracks));
    }

    private async Task<bool> FolderIsOneRelease(string directory, CancellationToken cancellationToken) =>
        OneRelease(directory, await TracksInFolder(directory, cancellationToken));

    /// <summary>An untagged file's album is named after its folder (see GetAlbumBulk): beside other album names, that
    /// name stands for no tag. A folder whose tracks all carry its name is one album, tagged so or not.</summary>
    private static bool OneRelease(string directory, List<FolderTrack> tracks)
    {
        var folderName = Path.GetFileName(directory);
        if (tracks.Count > 0 && tracks.All(t => t.AlbumName == folderName))
            return true;
        return IndexerService.OneRelease(tracks.Select(t => t.AlbumName == folderName ? null : t.AlbumName));
    }

    private record FolderTrack(Guid AlbumId, string AlbumName);

    /// <summary>The indexed files directly in the folder, with their albums.</summary>
    private async Task<List<FolderTrack>> TracksInFolder(string directory, CancellationToken cancellationToken)
    {
        var prefix = directory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return (await _context.Tracks
                .Where(t => t.AudioFile.FilePath.StartsWith(prefix))
                .Select(t => new { t.AlbumId, t.Album.Name, t.AudioFile.FilePath })
                .ToListAsync(cancellationToken))
            .Where(t => Path.GetDirectoryName(t.FilePath) == directory)
            .Select(t => new FolderTrack(t.AlbumId, t.Name))
            .ToList();
    }
}
