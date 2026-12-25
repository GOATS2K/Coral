using Coral.Services.Indexer;
using System.Collections.Concurrent;
using Coral.BulkExtensions;
using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

public interface IArtworkService
{
    /// <summary>Whether artwork can be read here; when not, says why once per process and callers skip artwork.</summary>
    bool CanReadImages();
    Task ProcessArtwork(Album album, string artworkPath);
    Task ProcessArtworksBulk(Dictionary<Album, string> albumsWithArtwork);
    Task<List<Artwork>> ProcessArtworksParallel(Dictionary<Guid, string> albumArtworkPaths, CancellationToken cancellationToken = default);
    /// <summary>Removes copies made by ExtractEmbeddedArtwork and CopyFolderArtwork that no album will use.</summary>
    void DiscardCopies(IEnumerable<string> artworkPaths);
    Task<string?> ExtractEmbeddedArtwork(ATL.Track track);
    Task<string> CopyFolderArtwork(string imagePath);
    Task<string?> GetArtworkPath(Guid artworkId, ArtworkSize size);
    Task DeleteArtwork(Artwork artwork);
    /// <summary>
    /// Makes a copy of the picture the album's cover (none: the album shows no cover), and saves the database with it.
    /// </summary>
    Task Show(Guid albumId, string? picture);
    /// <summary>Removes the artwork's files in the data directory; the database row is left to the caller.</summary>
    void DeleteFiles(Artwork artwork);
    Task<string[]> GetProminentColors(Guid artworkId);
    Task<string?> GetAlbumArtwork(Guid albumId, ArtworkSize size);
}

public class ArtworkService : IArtworkService
{
    private readonly CoralDbContext _context;
    private readonly ILogger<ArtworkService> _logger;
    private readonly SemaphoreSlim _semaphore;

    // The music file or folder image each copy in Extracted Artwork came from, until it is processed: a failure names
    // the file the user can fix, not the copy
    private static readonly ConcurrentDictionary<string, string> CopySources = new();

    private static int _reportedUnavailable;

    /// <summary>
    /// Whether artwork can be read at all; when SkiaSharp's native library doesn't load, says so once (per process)
    /// and artwork is skipped, so tracks still index.
    /// </summary>
    public bool CanReadImages()
    {
        if (ArtworkImage.Unavailable is not { } problem)
            return true;
        if (Interlocked.Exchange(ref _reportedUnavailable, 1) == 0)
        {
            _logger.LogError("{Problem}", problem);
            _logger.LogDebug("Image library load failure: {Detail}", ArtworkImage.UnavailableDetail);
        }
        return false;
    }

    public ArtworkService(CoralDbContext context, ILogger<ArtworkService> logger)
    {
        _context = context;
        _logger = logger;
        _semaphore = new SemaphoreSlim(Environment.ProcessorCount);
    }

    public async Task<string?> GetArtworkPath(Guid artworkId, ArtworkSize size)
    {
        var artwork = await _context.Artworks
            .Where(a => a.Id == artworkId)
            .FirstOrDefaultAsync();

        if (artwork == null) return null;

        return artwork.GetPath(size);
    }

    public async Task<string?> ExtractEmbeddedArtwork(ATL.Track track)
    {
        var outputDir = ApplicationConfiguration.ExtractedArtwork;
        // ensure directory is created
        Directory.CreateDirectory(outputDir);

        var guid = Guid.NewGuid();
        var outputFile = Path.Join(outputDir, $"{guid}.jpg");

        if (!CanReadImages())
            return null;
        var artwork = Indexer.AlbumArtworkSource.Picture(track);
        if (artwork == null)
        {
            return null;
        }

        _logger.LogDebug("Found embedded artwork in file {Track}", track.Path);
        try
        {
            await Task.Run(() => ArtworkImage.SaveAsJpeg(artwork.PictureData, outputFile));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Couldn't read the picture embedded in {Track}: {Reason}", track.Path, ex.Message);
            if (File.Exists(outputFile))
                File.Delete(outputFile);
            return null;
        }
        CopySources[outputFile] = track.Path;
        return outputFile;
    }

    /// <summary>
    /// A copy of a folder image in the data directory, so the album keeps its art (original size included) when the
    /// music folder's image is moved or deleted.
    /// </summary>
    public async Task<string> CopyFolderArtwork(string imagePath)
    {
        var outputDir = ApplicationConfiguration.ExtractedArtwork;
        Directory.CreateDirectory(outputDir);
        var outputFile = Path.Join(outputDir, $"{Guid.NewGuid()}{Path.GetExtension(imagePath).ToLowerInvariant()}");
        await using (var source = File.OpenRead(imagePath))
        await using (var target = File.Create(outputFile))
        {
            await source.CopyToAsync(target);
        }
        _logger.LogDebug("Copied folder artwork {Image}", imagePath);
        CopySources[outputFile] = imagePath;
        return outputFile;
    }

    public async Task ProcessArtwork(Album album, string artworkPath)
    {
        if (!CanReadImages())
            return;
        var guid = Guid.NewGuid();
        var outputDir = Path.Join(ApplicationConfiguration.Thumbnails, guid.ToString());
        Directory.CreateDirectory(outputDir);

        _logger.LogDebug("Processing artwork for album {AlbumTitle}", album.Name);

        // Extract prominent colors
        var prominentColors = await GetProminentColorsForImage(artworkPath);


        var artworkPaths = await Task.Run(() => RenderSizes(artworkPath, outputDir));

        // Create single artwork with all paths in JSON
        album.Artwork = new Artwork
        {
            Paths = artworkPaths,
            Colors = prominentColors,
            AlbumId = album.Id
        };

        await _context.SaveChangesAsync();
    }

    public async Task ProcessArtworksBulk(Dictionary<Album, string> albumsWithArtwork)
    {
        if (!albumsWithArtwork.Any() || !CanReadImages())
            return;

        _logger.LogInformation("Starting bulk artwork processing for {AlbumCount} albums", albumsWithArtwork.Count);


        var artworksToInsert = new List<Artwork>();

        // Process each album's artwork and create Artwork entities
        foreach (var (album, artworkPath) in albumsWithArtwork)
        {
            var outputDir = Path.Join(ApplicationConfiguration.Thumbnails, Guid.NewGuid().ToString());
            try
            {
                Directory.CreateDirectory(outputDir);

                _logger.LogDebug("Processing artwork for album {AlbumName}", album.Name);

                // Extract prominent colors once
                var prominentColors = await GetProminentColorsForImage(artworkPath);

                var artworkPaths = await Task.Run(() => RenderSizes(artworkPath, outputDir));

                // Create single artwork entity with JSON paths
                artworksToInsert.Add(new Artwork
                {
                    Id = Guid.NewGuid(),
                    Paths = artworkPaths,
                    Colors = prominentColors,
                    AlbumId = album.Id,
                    CreatedAt = DateTime.UtcNow
                });

                _logger.LogDebug("Processed artwork for album: {AlbumName}", album.Name);
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Couldn't read the cover {ArtworkPath} for album {AlbumName}: {Reason}",
                    SourceOf(artworkPath), album.Name, Reason(ex, artworkPath));
                Discard(artworkPath, outputDir);
            }
            finally
            {
                CopySources.TryRemove(artworkPath, out _);
            }
        }

        // Bulk insert all artworks
        if (artworksToInsert.Any())
        {
            await _context.Artworks.AddRangeAsync(artworksToInsert);
            await _context.SaveChangesAsync();

            _logger.LogInformation(
                "Bulk artwork processing completed: {Artworks} artworks inserted for {Albums} albums",
                artworksToInsert.Count, albumsWithArtwork.Count);
        }
    }

    /// <summary>The artwork of each album. On cancellation it throws, and removes what it made and was given.</summary>
    public async Task<List<Artwork>> ProcessArtworksParallel(Dictionary<Guid, string> albumArtworkPaths, CancellationToken cancellationToken = default)
    {
        if (!albumArtworkPaths.Any() || !CanReadImages())
            return new List<Artwork>();

        _logger.LogInformation("Starting parallel artwork processing for {AlbumCount} albums", albumArtworkPaths.Count);


        // Use ConcurrentBag for thread-safe collection
        var artworkResults = new System.Collections.Concurrent.ConcurrentBag<Artwork>();

        // Process albums in parallel with bounded parallelism
        var processingTasks = albumArtworkPaths.Select(async kvp =>
        {
            var outputDir = Path.Join(ApplicationConfiguration.Thumbnails, Guid.NewGuid().ToString());
            await _semaphore.WaitAsync();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var albumId = kvp.Key;
                var artworkPath = kvp.Value;
                Directory.CreateDirectory(outputDir);

                _logger.LogDebug("Processing artwork for album {AlbumId}", albumId);

                // Extract prominent colors once
                var prominentColors = await GetProminentColorsForImage(artworkPath);

                var artworkPaths = await Task.Run(() => RenderSizes(artworkPath, outputDir));

                // Create single artwork entity
                var artwork = new Artwork
                {
                    Id = Guid.NewGuid(),
                    Paths = artworkPaths,
                    Colors = prominentColors,
                    AlbumId = albumId,
                    CreatedAt = DateTime.UtcNow
                };

                artworkResults.Add(artwork);
                _logger.LogDebug("Processed artwork for album {AlbumId}", albumId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Discard(kvp.Value, outputDir);
            }
            catch (Exception ex)
            {
                // The source's path names the album's folder or track; the album ID is for the database
                _logger.LogWarning("Couldn't read the cover {ArtworkPath}: {Reason} (album {AlbumId})",
                    SourceOf(kvp.Value), Reason(ex, kvp.Value), kvp.Key);
                Discard(kvp.Value, outputDir);
            }
            finally
            {
                CopySources.TryRemove(kvp.Value, out _);
                _semaphore.Release();
            }
        });

        // Wait for all parallel processing to complete
        await Task.WhenAll(processingTasks);

        var allArtworks = artworkResults.ToList();
        if (cancellationToken.IsCancellationRequested)
        {
            foreach (var artwork in allArtworks)
                Discard(artwork.GetPath(ArtworkSize.Original), Path.GetDirectoryName(artwork.GetPath(ArtworkSize.Small))!);
            cancellationToken.ThrowIfCancellationRequested();
        }

        _logger.LogInformation(
            "Parallel artwork processing completed: {Artworks} artworks created for {Albums} albums",
            allArtworks.Count, albumArtworkPaths.Count);

        return allArtworks;
    }

    public async Task<string[]> GetProminentColors(Guid artworkId)
    {
        var artwork = await _context.Artworks
            .FirstOrDefaultAsync(t => t.Id == artworkId);

        if (artwork == null)
            return [];

        return artwork.Colors;
    }

    public async Task<string?> GetAlbumArtwork(Guid albumId, ArtworkSize size)
    {
        albumId = await AlbumRedirects.ResolveOrSame(_context, albumId);
        var artwork = await _context.Artworks.FirstOrDefaultAsync(t => t.AlbumId == albumId);

        if (artwork == null) return null;

        return artwork.GetPath(size);
    }

    private async Task<string[]> GetProminentColorsForImage(string filePath)
    {
        var colors = await Task.Run(() => ArtworkImage.ProminentColors(filePath));
        _logger.LogDebug("Successfully got artwork colors for {FilePath}", filePath);
        return colors;
    }

    /// <summary>The exception's message with the internal copy's path replaced by its source.</summary>
    private static string Reason(Exception ex, string artworkPath) =>
        ex.Message.Replace(artworkPath, SourceOf(artworkPath));

    /// <summary>The music file or folder image a copy came from, or the path itself when it is no copy.</summary>
    private static string SourceOf(string artworkPath) => CopySources.GetValueOrDefault(artworkPath, artworkPath);

    /// <summary>
    /// After a failure: removes the thumbnails folder, and the copy in Extracted Artwork, which nothing will point at.
    /// A path outside the data directory (an image in the music folder) is left alone.
    /// </summary>
    private void Discard(string artworkPath, string? thumbnailDir)
    {
        try
        {
            if (Directory.Exists(thumbnailDir))
                Directory.Delete(thumbnailDir, recursive: true);
            if (artworkPath.StartsWith(ApplicationConfiguration.ExtractedArtwork) && File.Exists(artworkPath))
                File.Delete(artworkPath);
        }
        catch (IOException ex)
        {
            _logger.LogWarning("Couldn't remove the leftovers of {ArtworkPath}: {Reason}", artworkPath, ex.Message);
        }
    }

    public void DiscardCopies(IEnumerable<string> artworkPaths)
    {
        foreach (var path in artworkPaths)
        {
            CopySources.TryRemove(path, out _);
            Discard(path, thumbnailDir: null);
        }
    }

    // Thumbnails written next to the original (which stays where it is)
    private static readonly (ArtworkSize Size, int Pixels)[] Thumbnails = [(ArtworkSize.Small, 100), (ArtworkSize.Medium, 300)];

    /// <summary>The original's path and size, and square JPEG thumbnails written to <paramref name="outputDir"/>.</summary>
    private static List<ArtworkPath> RenderSizes(string artworkPath, string outputDir)
    {
        var (width, height) = ArtworkImage.Dimensions(artworkPath);
        var paths = new List<ArtworkPath>
        {
            new() { Size = ArtworkSize.Original, Width = width, Height = height, Path = artworkPath },
        };
        foreach (var (size, pixels) in Thumbnails)
        {
            var outputFile = Path.Join(outputDir, $"{size}.jpg");
            ArtworkImage.SaveResizedJpeg(artworkPath, outputFile, pixels, pixels);
            paths.Add(new ArtworkPath { Size = size, Width = pixels, Height = pixels, Path = outputFile });
        }
        return paths;
    }

    private static int _coversChanged;

    /// <summary>Goes up when a cover is changed or taken back: an answer cached with artwork addresses is old then.</summary>
    public static int CoversChanged => Volatile.Read(ref _coversChanged);

    public async Task Show(Guid albumId, string? picture)
    {
        List<Artwork> made = [];
        if (picture != null)
        {
            made = await ProcessArtworksParallel(new Dictionary<Guid, string> { [albumId] = await CopyFolderArtwork(picture) });
            if (made.Count == 0)
                throw new InvalidDataException($"Coral can't read the cover {picture}");
        }
        var old = await _context.Artworks.Where(a => a.AlbumId == albumId).ToListAsync();
        _context.Artworks.RemoveRange(old);
        _context.Artworks.AddRange(made);
        await _context.SaveChangesAsync();
        Interlocked.Increment(ref _coversChanged);
        old.ForEach(DeleteFiles);
    }

    public async Task DeleteArtwork(Artwork artwork)
    {
        DeleteFiles(artwork);
        _context.Remove(artwork);
        await _context.SaveChangesAsync();
    }

    public void DeleteFiles(Artwork artwork)
    {
        // Delete all size variants from the Paths list
        var paths = artwork.Paths
            .Select(p => p.Path)
            .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith(ApplicationConfiguration.AppData));

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                _logger.LogInformation("Deleted local artwork file: {ArtworkPath}", path);
            }
        }

        // Clean up empty directories
        var firstPath = artwork.Paths.FirstOrDefault()?.Path;
        if (!string.IsNullOrEmpty(firstPath))
        {
            var parent = Directory.GetParent(firstPath)?.FullName;
            if (parent != null && Directory.Exists(parent) && !Directory.GetFiles(parent).Any())
            {
                Directory.Delete(parent);
            }
        }
    }
}
