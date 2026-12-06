using Coral.BulkExtensions;
using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

public interface IArtworkService
{
    Task ProcessArtwork(Album album, string artworkPath);
    Task ProcessArtworksBulk(Dictionary<Album, string> albumsWithArtwork);
    Task<List<Artwork>> ProcessArtworksParallel(Dictionary<Guid, string> albumArtworkPaths);
    Task<string?> ExtractEmbeddedArtwork(ATL.Track track);
    Task<string> CopyFolderArtwork(string imagePath);
    Task<string?> GetArtworkPath(Guid artworkId, ArtworkSize size);
    Task DeleteArtwork(Artwork artwork);
    Task<string[]> GetProminentColors(Guid artworkId);
    Task<string?> GetAlbumArtwork(Guid albumId, ArtworkSize size);
}

public class ArtworkService : IArtworkService
{
    private readonly CoralDbContext _context;
    private readonly ILogger<ArtworkService> _logger;
    private readonly SemaphoreSlim _semaphore;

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

        var artwork = Indexer.AlbumArtworkSource.Picture(track);
        if (artwork == null)
        {
            return null;
        }

        _logger.LogDebug("Found embedded artwork in file {Track}", track.Path);
        await Task.Run(() => ArtworkImage.SaveAsJpeg(artwork.PictureData, outputFile));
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
        return outputFile;
    }

    public async Task ProcessArtwork(Album album, string artworkPath)
    {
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
        if (!albumsWithArtwork.Any())
            return;

        _logger.LogInformation("Starting bulk artwork processing for {AlbumCount} albums", albumsWithArtwork.Count);


        var artworksToInsert = new List<Artwork>();

        // Process each album's artwork and create Artwork entities
        foreach (var (album, artworkPath) in albumsWithArtwork)
        {
            try
            {
                var guid = Guid.NewGuid();
                var outputDir = Path.Join(ApplicationConfiguration.Thumbnails, guid.ToString());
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
                _logger.LogWarning("Couldn't process the artwork {ArtworkPath} for album {AlbumName}: {Reason}",
                    artworkPath, album.Name, ex.Message);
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

    public async Task<List<Artwork>> ProcessArtworksParallel(Dictionary<Guid, string> albumArtworkPaths)
    {
        if (!albumArtworkPaths.Any())
            return new List<Artwork>();

        _logger.LogInformation("Starting parallel artwork processing for {AlbumCount} albums", albumArtworkPaths.Count);


        // Use ConcurrentBag for thread-safe collection
        var artworkResults = new System.Collections.Concurrent.ConcurrentBag<Artwork>();

        // Process albums in parallel with bounded parallelism
        var processingTasks = albumArtworkPaths.Select(async kvp =>
        {
            await _semaphore.WaitAsync();
            try
            {
                var albumId = kvp.Key;
                var artworkPath = kvp.Value;

                var guid = Guid.NewGuid();
                var outputDir = Path.Join(ApplicationConfiguration.Thumbnails, guid.ToString());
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
            catch (Exception ex)
            {
                _logger.LogWarning("Couldn't process the artwork {ArtworkPath} for album {AlbumId}: {Reason}",
                    kvp.Value, kvp.Key, ex.Message);
            }
            finally
            {
                _semaphore.Release();
            }
        });

        // Wait for all parallel processing to complete
        await Task.WhenAll(processingTasks);

        var allArtworks = artworkResults.ToList();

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

    public async Task DeleteArtwork(Artwork artwork)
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

        _context.Remove(artwork);
        await _context.SaveChangesAsync();
    }
}
