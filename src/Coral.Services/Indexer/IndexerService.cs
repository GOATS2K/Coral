using System.Text;
using System.Text.RegularExpressions;
using Coral.BulkExtensions;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Indexer;

public interface IIndexerService
{
    Task DeleteTrack(string filePath);
    Task HandleRename(string oldPath, string newPath);

    IAsyncEnumerable<IndexEvent> IndexDirectoryGroups(
        IAsyncEnumerable<DirectoryGroup> directoryGroups,
        MusicLibrary library,
        CancellationToken cancellationToken = default);

    Task FinalizeIndexing(MusicLibrary library, CancellationToken cancellationToken = default);
}

public enum IndexerOperation
{
    Create, Update, Delete
}

public record IndexEvent(IndexerOperation Operation, string FilePath, Track? Track);

public class IndexerService : IIndexerService
{
    private readonly CoralDbContext _context;
    private readonly ISearchService _searchService;
    private readonly IArtworkService _artworkService;
    private readonly IEmbeddingService _embeddingService;
    private readonly ILogger<IndexerService> _logger;

    private const int DirectoriesPerBatch = 50; // ~500-1000 tracks per batch


    public IndexerService(
        CoralDbContext context,
        ISearchService searchService,
        ILogger<IndexerService> logger,
        IArtworkService artworkService,
        IEmbeddingService embeddingService)
    {
        _context = context;
        _searchService = searchService;
        _logger = logger;
        _artworkService = artworkService;
        _embeddingService = embeddingService;
    }


    public async Task DeleteTrack(string filePath)
    {
        var track = await _context.Tracks
            .Include(t => t.AudioFile)
            .FirstOrDefaultAsync(t => t.AudioFile.FilePath == filePath);

        if (track == null)
        {
            _logger.LogWarning("Track {FilePath} not found", filePath);
            return;
        }

        _context.Tracks.Remove(track);
        await _context.SaveChangesAsync();
        await DeleteEmptyArtistsAndAlbums();
    }

    public async Task HandleRename(string oldPath, string newPath)
    {
        var audioFile = await _context.AudioFiles.FirstOrDefaultAsync(af => af.FilePath == oldPath);
        if (audioFile == null)
        {
            _logger.LogWarning("Audio file {OldPath} not found", oldPath);
            return;
        }

        audioFile.FilePath = newPath;
        audioFile.UpdatedAt = File.GetLastWriteTimeUtc(newPath);
        await _context.SaveChangesAsync();
    }

    private readonly Dictionary<Guid, string> _albumsForArtworkProcessing = new();

    // Albums given artwork during this scan: each is picked once, so an album spread over folders (CD1, CD2) or
    // batches doesn't flip between pictures
    private readonly HashSet<Guid> _albumsPickedThisScan = new();

    private async Task<List<IndexEvent>> IndexDirectory(List<FileInfo> tracksInDirectory, MusicLibrary library)
    {
        var analyzedTracks = await ReadTracksInDirectory(tracksInDirectory);
        bool folderIsAlbum = analyzedTracks
            .Select(x => x.Album)
            .Distinct().Count() == 1;

        var parent = Directory.GetParent(tracksInDirectory.First().FullName)?.FullName;

        if (folderIsAlbum)
        {
            _logger.LogDebug("Indexing {Path} as album", parent);
            return await IndexAlbumBulk(analyzedTracks, library);
        }

        _logger.LogDebug("Indexing {Path} as single files", parent);
        return await IndexSingleFilesBulk(analyzedTracks, library);
    }

    private async Task<List<IndexEvent>> IndexAlbumBulk(List<ATL.Track> tracks, MusicLibrary library)
    {
        // In album order, so album credits come out in the order they first appear
        tracks = tracks
            .OrderBy(t => t.DiscNumber ?? 0)
            .ThenBy(t => t.TrackNumber ?? 0)
            .ThenBy(t => t.Path, StringComparer.Ordinal)
            .ToList();

        // Parse all artists for all tracks (deduplicated automatically by BulkInsertContext caching)
        var artistsForTracks = new Dictionary<ATL.Track, List<ArtistWithRole>>();
        foreach (var track in tracks)
        {
            var artists = await ParseArtistsBulk(track.Artist, track.Title);
            artistsForTracks.Add(track, artists);
        }

        // Collect all unique album artists from all tracks (for various artist releases), in order of appearance
        var allArtistsWithRoles = tracks.SelectMany(t => artistsForTracks[t]).ToList();
        var albumArtists = allArtistsWithRoles
            .GroupBy(a => a.ArtistId)
            .Select(g => g.First()) // Take first occurrence of each unique artist
            .ToList();

        // Get or create album with bulk caching. Its type is set after the scan (AlbumTypes).
        var firstTrack = tracks.First();
        var album = await GetAlbumBulk(albumArtists, firstTrack);
        await PickArtwork(album, tracks, folderIsAlbum: true);

        // Index each track
        List<IndexEvent> events = [];
        foreach (var trackToIndex in tracks)
        {
            var trackGenres = await GetGenresBulk(trackToIndex.Genre);

            events.Add(await IndexTrackBulk(artistsForTracks[trackToIndex], album, trackGenres, trackToIndex, library));
        }

        return events;
    }

    private async Task<List<IndexEvent>> IndexSingleFilesBulk(List<ATL.Track> tracks, MusicLibrary library)
    {
        List<IndexEvent> events = [];
        var tracksByAlbum = new Dictionary<Guid, AlbumTracks>();
        foreach (var track in tracks)
        {
            var artists = await ParseArtistsBulk(track.Artist, track.Title);
            var genres = await GetGenresBulk(track.Genre);

            // Create single-track album
            var album = await GetAlbumBulk(artists, track);
            if (!tracksByAlbum.TryGetValue(album.Id, out var entry))
            {
                entry = new AlbumTracks(album, []);
                tracksByAlbum[album.Id] = entry;
            }
            entry.Tracks.Add(track);

            events.Add(await IndexTrackBulk(artists, album, genres, track, library));
        }

        // Each album from its own tracks' art; a mixed folder's loose image belongs to none of them
        foreach (var (album, albumTracks) in tracksByAlbum.Values)
        {
            await PickArtwork(album, AlbumOrder(albumTracks), folderIsAlbum: false);
        }
        return events;
    }

    private record AlbumTracks(Album Album, List<ATL.Track> Tracks);

    private static List<ATL.Track> AlbumOrder(IEnumerable<ATL.Track> tracks) => tracks
        .OrderBy(t => t.DiscNumber ?? 0)
        .ThenBy(t => t.TrackNumber ?? 0)
        .ThenBy(t => t.Path, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Queues the album's artwork (see AlbumArtworkSource): the first of these tracks with embedded art, else, for a
    /// folder that is one album, its image. On a rescan, a track's own art replaces what the album had; a folder
    /// image only fills an album that has none.
    /// </summary>
    private async Task PickArtwork(Album album, List<ATL.Track> tracksInAlbumOrder, bool folderIsAlbum)
    {
        if (_albumsPickedThisScan.Contains(album.Id))
            return;

        string? artworkPath = null;
        if (AlbumArtworkSource.FirstWithPicture(tracksInAlbumOrder) is { } withPicture)
        {
            artworkPath = await _artworkService.ExtractEmbeddedArtwork(withPicture);
        }
        else if (folderIsAlbum
                 && AlbumArtworkSource.FolderImage(Path.GetDirectoryName(tracksInAlbumOrder[0].Path)) is { } image
                 && !await _context.Artworks.AnyAsync(a => a.AlbumId == album.Id))
        {
            artworkPath = await _artworkService.CopyFolderArtwork(image);
        }

        if (artworkPath == null)
            return;
        _albumsPickedThisScan.Add(album.Id);
        _albumsForArtworkProcessing[album.Id] = artworkPath;
    }

    private async Task<IndexEvent> IndexTrackBulk(
        List<ArtistWithRole> artists,
        Album album,
        List<Genre> genres,
        ATL.Track atlTrack,
        MusicLibrary library)
    {
        // Check if track already exists (for rescans)
        var existingTrack = await _context.Tracks
            .Include(t => t.AudioFile)
            .FirstOrDefaultAsync(t => t.AudioFile.FilePath == atlTrack.Path);

        if (existingTrack == null)
            return new IndexEvent(IndexerOperation.Create, atlTrack.Path,
                await CreateTrackBulk(artists, album, genres, atlTrack, library));
        
        return new IndexEvent(IndexerOperation.Update, atlTrack.Path, await UpdateTrackBulk(existingTrack, artists, album, genres, atlTrack));
    }

    private async Task<Track> CreateTrackBulk(
        List<ArtistWithRole> artists,
        Album album,
        List<Genre> genres,
        ATL.Track atlTrack,
        MusicLibrary library)
    {
        // Get or create audio metadata (cached automatically)
        var audioMetadata = await _context.AudioMetadata.GetOrAddBulk(
            am => new {am.Codec, am.Bitrate, am.SampleRate, am.BitDepth, am.Channels},
            () => new AudioMetadata
            {
                Id = Guid.NewGuid(),
                Codec = atlTrack.AudioFormat.ShortName,
                Bitrate = atlTrack.Bitrate,
                SampleRate = atlTrack.SampleRate,
                Channels = atlTrack.ChannelsArrangement?.NbChannels,
                BitDepth = atlTrack.BitDepth != -1 ? atlTrack.BitDepth : null,
                CreatedAt = DateTime.UtcNow
            });

        // Create new audio file using bulk extensions
        var audioFile = await _context.AudioFiles.GetOrAddBulk(
            af => af.FilePath,
            () => new AudioFile
            {
                Id = Guid.NewGuid(),
                FilePath = atlTrack.Path,
                UpdatedAt = File.GetLastWriteTimeUtc(atlTrack.Path),
                FileSizeInBytes = new FileInfo(atlTrack.Path).Length,
                Codec = AtlCodec.From(atlTrack),
                AudioMetadata = audioMetadata,
                AudioMetadataId = audioMetadata.Id,
                Library = library,
                LibraryId = library.Id,
                CreatedAt = DateTime.UtcNow
            });

        // Build SearchText for track
        var trackTitle = TextSanitizer.SanitizeForUtf8(!string.IsNullOrEmpty(atlTrack.Title)
            ? atlTrack.Title
            : Path.GetFileName(atlTrack.Path))!;
        var trackIsrc = TextSanitizer.SanitizeForUtf8(atlTrack.ISRC);
        var searchText = BuildTrackSearchText(
            trackTitle,
            artists,
            album.Name,
            album.ReleaseYear,
            GenreSearchText(genres),
            album.Label?.Name,
            album.CatalogNumber,
            trackIsrc);

        // Create new track using bulk extensions
        var track = await _context.Tracks.GetOrAddBulk(
            t => t.AudioFile!.FilePath,
            () => new Track
            {
                Id = Guid.NewGuid(),
                Title = trackTitle,
                Comment = TextSanitizer.SanitizeForUtf8(atlTrack.Comment),
                Genre = genres.FirstOrDefault(),
                GenreId = genres.FirstOrDefault()?.Id,
                DiscNumber = atlTrack.DiscNumber,
                TrackNumber = atlTrack.TrackNumber,
                DurationInSeconds = atlTrack.Duration,
                Isrc = trackIsrc,
                Album = album,
                AlbumId = album.Id,
                AudioFile = audioFile,
                AudioFileId = audioFile.Id,
                ArtistTag = TextSanitizer.SanitizeForUtf8(atlTrack.Artist),
                SearchText = searchText,
                CreatedAt = DateTime.UtcNow
            });

        // Register track-artist relationships for new tracks, in the order they appear
        for (var i = 0; i < artists.Count; i++)
        {
            _context.AddRelationshipBulk(track, artists[i], AppearanceOrder(i));
        }

        // And its genres, in the order the tag lists them
        for (var i = 0; i < genres.Count; i++)
        {
            _context.AddRelationshipBulk(track, genres[i], AppearanceOrder(i));
        }

        _logger.LogDebug("Created new track: {TrackPath}", atlTrack.Path);
        return track;
    }

    private async Task<Track> UpdateTrackBulk(
        Track existingTrack,
        List<ArtistWithRole> newArtists,
        Album newAlbum,
        List<Genre> newGenres,
        ATL.Track atlTrack)
    {
        var newGenre = newGenres.FirstOrDefault();
        var existingGenreIds = await _context.Set<TrackGenre>()
            .Where(l => l.TrackId == existingTrack.Id)
            .OrderBy(l => l.AppearanceOrder)
            .Select(l => l.GenreId)
            .ToListAsync();
        var genresChanged = !existingGenreIds.SequenceEqual(newGenres.Select(g => g.Id));

        // Query existing artist IDs directly from the database without loading the collection
        // This avoids tracking the ArtistWithRole entities, which would cause conflicts later
        // when we try to add new artists with the same IDs
        // In appearance order, so a change of order alone also counts as a change
        var existingArtistIds = await _context.Set<TrackArtist>()
            .Where(l => l.TracksId == existingTrack.Id)
            .OrderBy(l => l.AppearanceOrder)
            .Select(l => new { l.ArtistWithRole.ArtistId, l.ArtistWithRole.Role })
            .AsNoTracking()
            .ToListAsync();

        var newArtistIds = newArtists
            .Select(a => new { a.ArtistId, a.Role })
            .ToList();

        var artistsChanged = !existingArtistIds.SequenceEqual(newArtistIds);

        // If album, genre, or artists changed, we need to persist the bulk cache first
        // because the new entities might only exist in the bulk cache, not in the database
        if (existingTrack.AlbumId != newAlbum.Id || genresChanged || existingTrack.GenreId != newGenre?.Id || artistsChanged)
        {
            await _context.SaveBulkChangesAsync();
        }

        // Update existing audio file through EF Core (scalar properties only)
        var audioFile = existingTrack.AudioFile!;
        var currentFileInfo = new FileInfo(atlTrack.Path);
        audioFile.UpdatedAt = currentFileInfo.LastWriteTimeUtc;
        audioFile.FileSizeInBytes = currentFileInfo.Length;
        audioFile.Codec = AtlCodec.From(atlTrack); // null when ATL can't tell: probed on next delivery

        // Update existing track scalar properties
        existingTrack.Title = TextSanitizer.SanitizeForUtf8(!string.IsNullOrEmpty(atlTrack.Title)
            ? atlTrack.Title
            : Path.GetFileName(atlTrack.Path))!;
        existingTrack.Comment = TextSanitizer.SanitizeForUtf8(atlTrack.Comment);
        existingTrack.DiscNumber = atlTrack.DiscNumber;
        existingTrack.TrackNumber = atlTrack.TrackNumber;
        existingTrack.DurationInSeconds = atlTrack.Duration;
        existingTrack.Isrc = TextSanitizer.SanitizeForUtf8(atlTrack.ISRC);
        existingTrack.ArtistTag = TextSanitizer.SanitizeForUtf8(atlTrack.Artist);

        // Update album - instead of creating a new album when metadata changes,
        // update the existing album's properties to preserve artwork and other data
        if (existingTrack.AlbumId != newAlbum.Id)
        {
            // Load the existing album if not already loaded
            if (existingTrack.Album == null)
            {
                await _context.Entry(existingTrack).Reference(t => t.Album).LoadAsync();
            }

            // Check if metadata changed vs completely different album
            // Update the existing album's properties instead of creating a new one
            // This preserves artwork and treats it as the same album with updated metadata
            if (existingTrack.Album != null)
            {
                var albumName = !string.IsNullOrEmpty(atlTrack.Album)
                    ? atlTrack.Album
                    : Directory.GetParent(atlTrack.Path)?.Name;

                existingTrack.Album.Name = TextSanitizer.SanitizeForUtf8(albumName)!;
                existingTrack.Album.ReleaseYear = atlTrack.Year;
                existingTrack.Album.DiscTotal = atlTrack.DiscTotal;
                existingTrack.Album.TrackTotal = atlTrack.TrackTotal;
                existingTrack.Album.CatalogNumber = TextSanitizer.SanitizeForUtf8(atlTrack.CatalogNumber);
                existingTrack.Album.UpdatedAt = DateTime.UtcNow;

                // Update label if needed
                var newLabel = await GetRecordLabelBulk(atlTrack);
                if (existingTrack.Album.LabelId != newLabel?.Id)
                {
                    existingTrack.Album.Label = newLabel;
                    existingTrack.Album.LabelId = newLabel?.Id;
                }

                _logger.LogDebug("Track {TrackPath} album metadata updated: {AlbumName}",
                    atlTrack.Path, existingTrack.Album.Name);
            }
            else
            {
                // No existing album, use the new one from GetAlbumBulk
                existingTrack.Album = newAlbum;
                existingTrack.AlbumId = newAlbum.Id;
                _logger.LogDebug("Track {TrackPath} assigned to new album: {NewAlbum}",
                    atlTrack.Path, newAlbum.Name);
            }
        }

        // Update genre if changed
        if (existingTrack.GenreId != newGenre?.Id)
        {
            existingTrack.Genre = newGenre;
            existingTrack.GenreId = newGenre?.Id;
            _logger.LogDebug("Track {TrackPath} genre changed to {NewGenre}",
                atlTrack.Path, newGenre?.Name ?? "(none)");
        }

        if (genresChanged)
        {
            // Same as the credits below: replace the links by key, forgetting rows still tracked from this scan
            await _context.Set<TrackGenre>()
                .Where(l => l.TrackId == existingTrack.Id)
                .ExecuteDeleteAsync();
            foreach (var entry in _context.ChangeTracker.Entries<TrackGenre>()
                         .Where(e => e.Entity.TrackId == existingTrack.Id).ToList())
            {
                entry.State = EntityState.Detached;
            }
            _context.Set<TrackGenre>().AddRange(newGenres.Select((genre, i) => new TrackGenre
            {
                TrackId = existingTrack.Id,
                GenreId = genre.Id,
                AppearanceOrder = i,
            }));
        }

        // Update artist relationships if changed
        if (artistsChanged)
        {
            // Replace the track's credits with the new ones, in the order they appear.
            // The link rows are written by key, so no ArtistWithRole entity gets tracked.
            await _context.Set<TrackArtist>()
                .Where(l => l.TracksId == existingTrack.Id)
                .ExecuteDeleteAsync();
            // Rows added by an earlier update of this track in the same scan are still tracked: forget them
            foreach (var entry in _context.ChangeTracker.Entries<TrackArtist>()
                         .Where(e => e.Entity.TracksId == existingTrack.Id).ToList())
            {
                entry.State = EntityState.Detached;
            }
            _context.Set<TrackArtist>().AddRange(newArtists.DistinctBy(a => a.Id).Select((artist, i) => new TrackArtist
            {
                TracksId = existingTrack.Id,
                ArtistsId = artist.Id,
                AppearanceOrder = i,
            }));

            _logger.LogDebug("Track {TrackPath} artists changed", atlTrack.Path);
        }

        // Update SearchText for the track
        existingTrack.SearchText = BuildTrackSearchText(
            existingTrack.Title,
            newArtists,
            existingTrack.Album?.Name ?? newAlbum.Name,
            existingTrack.Album?.ReleaseYear ?? newAlbum.ReleaseYear,
            GenreSearchText(newGenres),
            existingTrack.Album?.Label?.Name ?? newAlbum.Label?.Name,
            existingTrack.Album?.CatalogNumber ?? newAlbum.CatalogNumber,
            existingTrack.Isrc);

        // Also update album SearchText if album metadata changed
        if (existingTrack.Album != null)
        {
            existingTrack.Album.SearchText = BuildAlbumSearchText(
                existingTrack.Album.Name,
                newArtists,
                existingTrack.Album.ReleaseYear,
                GenreSearchText(newGenres),
                existingTrack.Album.Label?.Name,
                existingTrack.Album.CatalogNumber);
        }

        // Save updates immediately via EF Core (don't mix with bulk operations)
        await _context.SaveChangesAsync();

        // Note: We don't call DeleteEmptyArtistsAndAlbums() here because:
        // - If only one track changes, old entities might not be empty yet
        // - Cleanup happens once at the end in FinalizeIndexing after all tracks are processed

        _logger.LogDebug("Updated existing track: {TrackPath}", atlTrack.Path);
        return existingTrack;
    }


    /// <summary>The genres a genre tag lists, in order ("House; Disco" gives two). Empty when there's no tag.</summary>
    private async Task<List<Genre>> GetGenresBulk(string? genreTag)
    {
        var genres = new List<Genre>();
        foreach (var name in GenreNames.Split(genreTag))
        {
            genres.Add(await _context.Genres.GetOrAddBulk(
                keySelector: g => g.Name,
                createFunc: () => new Genre
                {
                    Id = Guid.NewGuid(),
                    Name = name,
                    CreatedAt = DateTime.UtcNow
                }));
        }
        return genres;
    }

    private static string? GenreSearchText(List<Genre> genres) =>
        genres.Count > 0 ? string.Join(' ', genres.Select(g => g.Name)) : null;

    private async Task<Artist> GetArtistBulk(string artistName)
    {
        if (string.IsNullOrEmpty(artistName)) artistName = "Unknown Artist";

        // Sanitize artist name for UTF-8 compatibility
        var sanitizedName = TextSanitizer.SanitizeForUtf8(artistName)!;

        return await _context.Artists.GetOrAddBulk(
            keySelector: a => a.Name,
            createFunc: () =>
            {
                _logger.LogDebug("Creating new artist: {Artist}", sanitizedName);
                var original = sanitizedName.ToLowerInvariant();
                var normalized = original.RemoveDiacritics();
                return new Artist
                {
                    Id = Guid.NewGuid(),
                    Name = sanitizedName,
                    SearchText = original == normalized ? original : $"{original} {normalized}",
                    CreatedAt = DateTime.UtcNow
                };
            });
    }

    private async Task<List<ArtistWithRole>> GetArtistWithRoleBulk(List<string> artists, ArtistRole role)
    {
        var artistsWithRoles = new List<ArtistWithRole>();
        foreach (var artistName in artists)
        {
            var artist = await GetArtistBulk(artistName.Trim());

            var artistWithRole = await _context.ArtistsWithRoles.GetOrAddBulk(
                keySelector: awr => new {awr.ArtistId, awr.Role},
                createFunc: () => new ArtistWithRole
                {
                    Id = Guid.NewGuid(),
                    Artist = artist,
                    ArtistId = artist.Id,
                    Role = role,
                    CreatedAt = DateTime.UtcNow
                });

            // Ensure Artist navigation property is always set (important for keyword string generation)
            // GetOrAddBulk might return an existing entity from DB without navigation properties loaded
            if (artistWithRole.Artist == null)
            {
                artistWithRole.Artist ??= artist;
            }

            artistsWithRoles.Add(artistWithRole);
        }

        return artistsWithRoles;
    }

    private async Task<List<ArtistWithRole>> ParseArtistsBulk(string artist, string title)
    {
        // In the order they appear: the artist tag, then artists featured in the title, then remixers
        var artistList = new List<ArtistWithRole>();
        foreach (var credit in ArtistCredits.Parse(artist, title))
        {
            artistList.AddRange(await GetArtistWithRoleBulk([credit.Name], credit.Role));
        }

        return artistList;
    }

    private async Task<RecordLabel?> GetRecordLabelBulk(ATL.Track atlTrack)
    {
        var trackHasLabel = atlTrack.AdditionalFields.TryGetValue("LABEL", out var labelName);
        if (!trackHasLabel) return null;

        var sanitizedName = TextSanitizer.SanitizeForUtf8(labelName)!;

        return await _context.RecordLabels.GetOrAddBulk(
            keySelector: l => l.Name,
            createFunc: () => new RecordLabel
            {
                Id = Guid.NewGuid(),
                Name = sanitizedName,
                CreatedAt = DateTime.UtcNow
            });
    }

    private async Task<Album> GetAlbumBulk(List<ArtistWithRole> artists, ATL.Track atlTrack)
    {
        var albumName = !string.IsNullOrEmpty(atlTrack.Album)
            ? atlTrack.Album
            : Directory.GetParent(atlTrack.Path)?.Name;

        var label = await GetRecordLabelBulk(atlTrack);
        var sanitizedAlbumName = TextSanitizer.SanitizeForUtf8(albumName)!;
        var sanitizedCatalogNumber = TextSanitizer.SanitizeForUtf8(atlTrack.CatalogNumber);

        // Build SearchText for album
        var searchText = BuildAlbumSearchText(
            sanitizedAlbumName,
            artists,
            atlTrack.Year,
            atlTrack.Genre,
            label?.Name,
            sanitizedCatalogNumber);

        // Use composite key for album uniqueness
        var album = await _context.Albums.GetOrAddBulk(
            keySelector: a => new
            {
                a.Name,
                a.ReleaseYear,
                a.DiscTotal,
                a.TrackTotal
            },
            createFunc: () => new Album
            {
                Id = Guid.NewGuid(),
                Name = sanitizedAlbumName,
                ReleaseYear = atlTrack.Year,
                DiscTotal = atlTrack.DiscTotal,
                TrackTotal = atlTrack.TrackTotal,
                CatalogNumber = sanitizedCatalogNumber,
                Label = label,
                AlbumArtistTag = AlbumArtistTag(atlTrack),
                SearchText = searchText,
                CreatedAt = DateTime.UtcNow
            });

        // Register album-artist relationships if not already present, in the order they appear
        for (var i = 0; i < artists.Count; i++)
        {
            _context.AddRelationshipBulk(album, artists[i], AppearanceOrder(i));
        }

        return album;
    }
    
    private static Dictionary<string, object> AppearanceOrder(int order) =>
        new() { [nameof(TrackArtist.AppearanceOrder)] = order };

    /// <summary>The album artist tag as written, or null when the file has none.</summary>
    internal static string? AlbumArtistTag(ATL.Track atlTrack) =>
        string.IsNullOrWhiteSpace(atlTrack.AlbumArtist) ? null : TextSanitizer.SanitizeForUtf8(atlTrack.AlbumArtist);

    private static string BuildTrackSearchText(
        string title,
        IEnumerable<ArtistWithRole> artists,
        string albumName,
        int? releaseYear,
        string? genreName,
        string? labelName,
        string? catalogNumber,
        string? isrc)
    {
        var sb = new StringBuilder();
        sb.Append(title);
        foreach (var artist in artists)
        {
            sb.Append(' ').Append(artist.Artist.Name);
        }
        sb.Append(' ').Append(albumName);
        if (releaseYear.HasValue) sb.Append(' ').Append(releaseYear.Value);
        if (!string.IsNullOrEmpty(genreName)) sb.Append(' ').Append(genreName);
        if (!string.IsNullOrEmpty(labelName)) sb.Append(' ').Append(labelName);
        if (!string.IsNullOrEmpty(catalogNumber)) sb.Append(' ').Append(catalogNumber);
        if (!string.IsNullOrEmpty(isrc)) sb.Append(' ').Append(isrc);

        // Store both original (for exact match) and normalized (for diacritics-insensitive match)
        var original = sb.ToString().ToLowerInvariant();
        var normalized = original.RemoveDiacritics();
        return original == normalized ? original : $"{original} {normalized}";
    }

    private static string BuildAlbumSearchText(
        string albumName,
        IEnumerable<ArtistWithRole> artists,
        int? releaseYear,
        string? genreName,
        string? labelName,
        string? catalogNumber)
    {
        var sb = new StringBuilder();
        sb.Append(albumName);
        foreach (var artist in artists)
        {
            sb.Append(' ').Append(artist.Artist.Name);
        }
        if (releaseYear.HasValue) sb.Append(' ').Append(releaseYear.Value);
        if (!string.IsNullOrEmpty(genreName)) sb.Append(' ').Append(genreName);
        if (!string.IsNullOrEmpty(labelName)) sb.Append(' ').Append(labelName);
        if (!string.IsNullOrEmpty(catalogNumber)) sb.Append(' ').Append(catalogNumber);

        // Store both original (for exact match) and normalized (for diacritics-insensitive match)
        var original = sb.ToString().ToLowerInvariant();
        var normalized = original.RemoveDiacritics();
        return original == normalized ? original : $"{original} {normalized}";
    }

    private async Task<List<IndexEvent>> DeleteMissingTracks(MusicLibrary library)
    {
        var indexedFiles = _context.AudioFiles
            .Where(f => f.Library.Id == library.Id)
            .AsEnumerable();

        var missingFiles = indexedFiles
            .Where(f => !File.Exists(f.FilePath))
            .Select(f => new { f.Id, f.FilePath })
            .ToList();
        var missingFileIds =  missingFiles.Select(f => f.Id).ToList();

        if (!missingFiles.Any()) return [];

        // Get track IDs before deleting them (for embedding cleanup)
        var trackIds = await _context.Tracks
            .Where(t => missingFileIds.Contains(t.AudioFile.Id))
            .Select(t => t.Id)
            .ToListAsync();

        var deletedTracks = await _context.Tracks
            .Where(f => missingFileIds.Contains(f.AudioFile.Id))
            .ExecuteDeleteAsync();

        if (deletedTracks > 0)
        {
            _logger.LogInformation("Deleted {Tracks} missing tracks", deletedTracks);

            // Delete embeddings from DuckDB
            if (trackIds.Any())
            {
                try
                {
                    await _embeddingService.DeleteEmbeddingsAsync(trackIds);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to delete embeddings for {Count} tracks", trackIds.Count);
                }
            }
        }

        await DeleteEmptyArtistsAndAlbums();

        // Finally, delete the missing file entries
        await _context.AudioFiles
            .Where(f => missingFileIds.Contains(f.Id))
            .ExecuteDeleteAsync();
        
        return missingFiles.Select(m => new IndexEvent(IndexerOperation.Delete, m.FilePath, null)).ToList();
    }

    private async Task DeleteEmptyArtistsAndAlbums()
    {
        // Delete ArtistsWithRoles junction entries with no tracks
        var deletedArtistRoles = await _context.ArtistsWithRoles
            .Where(a => !a.Tracks.Any())
            .ExecuteDeleteAsync();

        if (deletedArtistRoles > 0)
        {
            _logger.LogInformation("Deleted {DeletedArtistRoles} artist roles with no tracks", deletedArtistRoles);
        }

        // Delete Artists with no roles (orphaned after relationship cleanup)
        var deletedArtists = await _context.Artists
            .Where(a => !_context.ArtistsWithRoles.Any(awr => awr.ArtistId == a.Id))
            .ExecuteDeleteAsync();

        if (deletedArtists > 0)
        {
            _logger.LogInformation("Deleted {DeletedArtists} orphaned artists", deletedArtists);
        }

        var emptyAlbumsArtwork = await _context.Albums
            .Include(t => t.Artwork)
            .Where(a => !a.Tracks.Any() && a.Artwork != null)
            .Select(a => a.Artwork!)
            .ToListAsync();

        foreach (var artwork in emptyAlbumsArtwork)
        {
            await _artworkService.DeleteArtwork(artwork);
        }

        var deletedAlbums = await _context.Albums
            .Where(a => !a.Tracks.Any())
            .ExecuteDeleteAsync();

        var deletedGenres = await GenreSplitBackfill.DeleteUnusedGenres(_context);
        if (deletedGenres > 0)
        {
            _logger.LogInformation("Deleted {DeletedGenres} genres no track uses", deletedGenres);
        }

        if (deletedAlbums > 0)
        {
            _logger.LogInformation("Deleted {DeletedAlbums} albums with no tracks", deletedAlbums);
        }
    }

    private async Task<MusicLibrary> GetLibrary(MusicLibrary library)
    {
        var existingLibrary = await _context.MusicLibraries.FindAsync(library.Id);
        return existingLibrary ?? library;
    }

    private async Task<List<ATL.Track>> ReadTracksInDirectory(List<FileInfo> tracksInDirectory)
    {
        var maxRetries = 10;
        var analyzedTracks = new List<ATL.Track>();

        foreach (var file in tracksInDirectory)
        {
            var retries = 0;
            while (retries < maxRetries)
            {
                try
                {
                    var track = new ATL.Track(file.FullName);
                    analyzedTracks.Add(track);
                    break;
                }
                catch (IOException ex)
                {
                    retries++;
                    _logger.LogWarning("Failed to read track {File} (attempt {Retry}/{Max}): {Error}",
                        file.FullName, retries, maxRetries, ex.Message);

                    if (retries >= maxRetries)
                    {
                        _logger.LogError("Failed to read track {File} after {Max} attempts", file.FullName, maxRetries);
                    }
                    else
                    {
                        await Task.Delay(100 * retries); // Exponential backoff
                    }
                }
            }
        }

        return analyzedTracks;
    }
    
    public async IAsyncEnumerable<IndexEvent> IndexDirectoryGroups(
        IAsyncEnumerable<DirectoryGroup> directoryGroups,
        MusicLibrary library,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken)
    {
        library = await GetLibrary(library);

        var events = await DeleteMissingTracks(library);
        foreach (var deleteEvent in events)
        {
            yield return deleteEvent;
        }

        var directoryCount = 0;
        await foreach (var directoryGroup in directoryGroups.WithCancellation(cancellationToken))
        {
            if (cancellationToken.IsCancellationRequested)
                yield break;

            var filesInDirectory = directoryGroup.Files;
            if (!filesInDirectory.Any())
            {
                _logger.LogWarning("Skipping empty directory {Directory}", directoryGroup.DirectoryPath);
                continue;
            }

            // Index the directory (stores in bulk context, doesn't save yet)
            foreach (var indexEvent in await IndexDirectory(filesInDirectory, library))
            {
                yield return indexEvent;
            }

            _logger.LogDebug("Completed indexing of {Path}", directoryGroup.DirectoryPath);
            directoryCount++;

            // Save incrementally to make tracks available for playback sooner
            if (directoryCount % DirectoriesPerBatch == 0)
            {
                await ProcessPendingArtworksAsync();
                var stats = await _context.SaveBulkChangesAsync(
                    new BulkInsertOptions { Logger = _logger },
                    retainCache: true,
                    cancellationToken);

                _logger.LogInformation(
                    "Incremental save: {Entities} entities, {Relationships} relationships ({Directories} directories processed)",
                    stats.TotalEntitiesInserted,
                    stats.TotalRelationshipsInserted,
                    directoryCount);
            }
        }
    }

    /// <summary>
    /// Processes pending artworks and adds them to the bulk context.
    /// Clears the artwork processing queue after completion.
    /// </summary>
    private async Task ProcessPendingArtworksAsync()
    {
        if (_albumsForArtworkProcessing.Count == 0)
            return;

        _logger.LogDebug("Processing artworks for {AlbumCount} albums", _albumsForArtworkProcessing.Count);
        var artworkEntities = await _artworkService.ProcessArtworksParallel(_albumsForArtworkProcessing);
        _albumsForArtworkProcessing.Clear();

        // A rescan's new pick replaces the album's old artwork (its files in the data directory go with it)
        var albumIds = artworkEntities.Select(a => a.AlbumId).ToList();
        var replaced = await _context.Artworks.Where(a => albumIds.Contains(a.AlbumId)).ToListAsync();
        foreach (var old in replaced)
        {
            await _artworkService.DeleteArtwork(old);
        }

        foreach (var artwork in artworkEntities)
        {
            await _context.Artworks.GetOrAddBulk(
                a => new { a.AlbumId },
                () => artwork);
        }
    }

    /// <summary>
    /// Finalizes indexing by saving all pending bulk operations and processing artworks.
    /// Must be called after IndexDirectoryGroups completes.
    /// </summary>
    public async Task FinalizeIndexing(MusicLibrary library, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        // Process any remaining artworks from the final batch
        await ProcessPendingArtworksAsync();
        _albumsPickedThisScan.Clear();

        // Save all remaining bulk operations
        var stats = await _context.SaveBulkChangesAsync(
            new BulkInsertOptions { Logger = _logger },
            retainCache: false,
            cancellationToken);

        _logger.LogInformation(
            "Bulk saved {Entities} entities and {Relationships} relationships in {Time:F2}s ({Rate:N0} entities/sec)",
            stats.TotalEntitiesInserted,
            stats.TotalRelationshipsInserted,
            stats.TotalTime.TotalSeconds,
            stats.TotalEntitiesInserted / stats.TotalTime.TotalSeconds);

        // Clear change tracker before cleanup to ensure fresh queries
        _context.ChangeTracker.Clear();

        // Clean up orphaned albums and artists (from album/genre changes during rescans)
        await DeleteEmptyArtistsAndAlbums();

        // Album types depend on all of an album's tracks, which can come from several folders
        var retyped = await AlbumTypes.Refresh(_context, cancellationToken);
        if (retyped > 0)
            _logger.LogInformation("Updated the type of {Count} albums", retyped);

        // So is the order of its tracks
        var reordered = await AlbumTrackOrder.Refresh(_context, cancellationToken);
        if (reordered > 0)
            _logger.LogInformation("Updated the album position of {Count} tracks", reordered);

        _logger.LogInformation("Finalized indexing for {Directory}", library.LibraryPath);

        // The change tracker was cleared above, so `library` is no longer tracked: write the column directly
        library.LastScan = DateTime.UtcNow;
        await _context.MusicLibraries
            .Where(l => l.Id == library.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.LastScan, library.LastScan), cancellationToken);
    }
}