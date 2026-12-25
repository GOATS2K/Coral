using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.History;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.Services.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Coral.Services;

public interface IHistoryService
{
    /// <summary>
    /// Records that a user played a track. Plays that started recently also raise the track playback event
    /// (Last.fm scrobbling). With a playId the play is stored under that id with 0 listened seconds, and logging
    /// the same id again changes nothing. A <paramref name="seed"/> names the recommendation the play came from
    /// (<see cref="ListeningSignal"/>); a seed that is not in the library, not the user's playlist, or the track
    /// itself is dropped.
    /// </summary>
    Task<LogPlayResult> LogPlay(Guid userId, Guid? deviceId, Guid trackId, DateTime? playedAtUtc = null,
        Guid? playlistId = null, Guid? playId = null, PlaySeed? seed = null);

    /// <summary>
    /// Raises a play's listened time to listenedSeconds (never lowers it). Must be 0 or more.
    /// </summary>
    Task<ListenedUpdate> UpdateListened(Guid userId, Guid playId, int listenedSeconds);

    /// <summary>
    /// What the user played recently, newest first: one entry per playlist played from, and one per album for
    /// every other play, each dated by its newest play.
    /// </summary>
    Task<List<RecentlyPlayedDto>> GetRecentlyPlayed(Guid userId, int limit);

    /// <summary>
    /// The albums the user played most: plays that count (<see cref="PlayCounting"/>) of each album's tracks
    /// summed, ties broken by the most recent play.
    /// </summary>
    Task<List<SimpleAlbumDto>> GetMostPlayedAlbums(Guid userId, int limit);

    /// <summary>
    /// Albums the user has not played yet, ranked by how similar they sound to what the user
    /// has played recently and often. Only plays that count (<see cref="PlayCounting"/>) are used. Empty when the user has no history or none of the
    /// played albums have embeddings yet.
    /// </summary>
    Task<List<AlbumRecommendationDto>> GetAlbumRecommendations(Guid userId, int limit);

    /// <summary>
    /// The user's most played tracks that the artist appears on in any role (main, guest, remixer),
    /// by count of plays that count (<see cref="PlayCounting"/>), then most recent play. Returns null if the artist does not exist.
    /// </summary>
    Task<PaginatedQuery<PlayedTrackDto>?> GetMostPlayedTracksByArtist(Guid userId, Guid artistId, int offset, int limit);
}

public enum LogPlayResult
{
    Logged,
    /// <summary>The user already logged a play with this id. Nothing changed.</summary>
    AlreadyLogged,
    TrackNotFound,
    /// <summary>Another user's play has this id.</summary>
    IdInUse,
    /// <summary>Both a seed track and a seed playlist were given.</summary>
    TwoSeeds,
}

/// <summary>The recommendation a play came from: a seed track or the playlist the suggestion was made for.</summary>
public record PlaySeed(Guid? TrackId, Guid? PlaylistId);

public enum ListenedUpdate
{
    /// <summary>The user has no play with this id.</summary>
    NotFound,
    /// <summary>The stored value was already this high.</summary>
    Unchanged,
    Updated,
    /// <summary>The value went up and this update made the play count.</summary>
    Counted,
}

public class HistoryService : IHistoryService
{
    /// <summary>Plays older than this are history being synced, not a track starting now.</summary>
    public static readonly TimeSpan LivePlayWindow = TimeSpan.FromMinutes(5);

    /// <summary>How many of the latest plays decide the seed albums.</summary>
    public const int SeedPlayWindow = 500;

    /// <summary>How many seed albums (with recommendations) feed the result.</summary>
    public const int MaxSeedAlbums = 5;

    /// <summary>How many seed albums to try at most, so albums without embeddings don't starve the result.</summary>
    public const int MaxSeedAttempts = 10;

    /// <summary>A play counts half as much towards its album's seed weight after this many days.</summary>
    public const double RecencyHalfLifeDays = 14;

    public const int MaxLimit = 50;

    private readonly CoralDbContext _context;
    private readonly ILibraryService _libraryService;
    private readonly IPlaybackService _playbackService;
    private readonly IMemoryCache _memoryCache;
    private readonly TimeProvider _timeProvider;
    private readonly IAlbumMappingHelper _albumMappingHelper;
    private readonly IFavoritedMappingHelper _favoritedMappingHelper;

    public HistoryService(
        CoralDbContext context,
        ILibraryService libraryService,
        IPlaybackService playbackService,
        IMemoryCache memoryCache,
        TimeProvider timeProvider,
        IAlbumMappingHelper albumMappingHelper,
        IFavoritedMappingHelper favoritedMappingHelper)
    {
        _context = context;
        _libraryService = libraryService;
        _playbackService = playbackService;
        _memoryCache = memoryCache;
        _timeProvider = timeProvider;
        _albumMappingHelper = albumMappingHelper;
        _favoritedMappingHelper = favoritedMappingHelper;
    }

    public async Task<LogPlayResult> LogPlay(Guid userId, Guid? deviceId, Guid trackId, DateTime? playedAtUtc = null,
        Guid? playlistId = null, Guid? playId = null, PlaySeed? seed = null)
    {
        if (seed is { TrackId: not null, PlaylistId: not null })
            return LogPlayResult.TwoSeeds;

        if (playId is { } existingId && await ExistingPlay(existingId, userId) is { } existing)
            return existing;

        if (!await _context.Tracks.AnyAsync(t => t.Id == trackId))
            return LogPlayResult.TrackNotFound;

        // Only the user's own playlists and the shared Liked Songs; anything else is dropped, not refused
        if (playlistId != null && !await _context.Playlists.AnyAsync(p =>
                p.Id == playlistId && (p.UserId == userId || p.UserId == null)))
            playlistId = null;

        // Seeds the app sends are dropped when they don't fit; a play never fails over its seed
        var seedTrackId = seed?.TrackId;
        if (seedTrackId != null && (seedTrackId == trackId || !await _context.Tracks.AnyAsync(t => t.Id == seedTrackId)))
            seedTrackId = null;
        var seedPlaylistId = seed?.PlaylistId;
        if (seedPlaylistId != null && !await _context.Playlists.AnyAsync(p =>
                p.Id == seedPlaylistId && (p.UserId == userId || p.UserId == null)))
            seedPlaylistId = null;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var playedAt = playedAtUtc ?? now;

        var play = new TrackPlay
        {
            UserId = userId,
            TrackId = trackId,
            DeviceId = deviceId,
            PlayedAt = playedAt,
            PlaylistId = playlistId,
            SeedTrackId = seedTrackId,
            SeedPlaylistId = seedPlaylistId,
            // An app that names its plays reports their listened time; older apps don't (null counts)
            ListenedSeconds = playId == null ? null : 0,
        };
        if (playId != null)
            play.Id = playId.Value;
        _context.TrackPlays.Add(play);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException) when (playId != null)
        {
            // The same id was logged at the same moment: the primary key let only one insert through
            _context.Entry(play).State = EntityState.Detached;
            if (await ExistingPlay(playId.Value, userId) is { } raced)
                return raced;
            throw;
        }

        // Only a track starting now is a playback event. Older plays being synced would confuse
        // listeners like the Last.fm plugin, which times scrobbles from one event to the next.
        if (now - playedAt <= LivePlayWindow)
        {
            var track = await _libraryService.GetTrackDto(trackId);
            if (track != null)
                _playbackService.RegisterPlayback(track);
        }

        return LogPlayResult.Logged;
    }

    private async Task<LogPlayResult?> ExistingPlay(Guid playId, Guid userId)
    {
        var owner = await _context.TrackPlays
            .Where(p => p.Id == playId)
            .Select(p => (Guid?)p.UserId)
            .FirstOrDefaultAsync();
        if (owner == null)
            return null;
        return owner == userId ? LogPlayResult.AlreadyLogged : LogPlayResult.IdInUse;
    }

    public async Task<ListenedUpdate> UpdateListened(Guid userId, Guid playId, int listenedSeconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(listenedSeconds);

        var duration = await _context.TrackPlays
            .Where(p => p.Id == playId && p.UserId == userId)
            .Select(p => (int?)p.Track.DurationInSeconds)
            .FirstOrDefaultAsync();
        if (duration == null)
            return ListenedUpdate.NotFound;

        // Each write is one conditional UPDATE, so two updates at once can't lower the value, and only one of
        // them can move the play across the threshold.
        var plays = _context.TrackPlays.Where(p => p.Id == playId && p.UserId == userId);
        var threshold = PlayCounting.Threshold(duration.Value);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (listenedSeconds >= threshold)
        {
            var crossed = await plays
                .Where(p => p.ListenedSeconds == null || p.ListenedSeconds < threshold)
                .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.ListenedSeconds, listenedSeconds)
                .SetProperty(p => p.UpdatedAt, now));
            if (crossed == 1)
            {
                await OnPlayCounted(playId);
                return ListenedUpdate.Counted;
            }
        }

        var raised = await plays
            .Where(p => p.ListenedSeconds == null || p.ListenedSeconds < listenedSeconds)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.ListenedSeconds, listenedSeconds)
                .SetProperty(p => p.UpdatedAt, now));
        return raised == 1 ? ListenedUpdate.Updated : ListenedUpdate.Unchanged;
    }

    /// <summary>
    /// The moment a play starts to count (runs once per play, from <see cref="UpdateListened"/>). The play's
    /// PlayedAt is when it started. Scrobbling hooks in here later.
    /// </summary>
    private Task OnPlayCounted(Guid playId) => Task.CompletedTask;

    private record SeedAlbum(Guid AlbumId, double Weight);

    private record Candidate(SimpleAlbumDto Album)
    {
        public double Score { get; set; }
        public int BestSimilarity { get; set; }
    }

    public async Task<List<AlbumRecommendationDto>> GetAlbumRecommendations(Guid userId, int limit)
    {
        limit = Math.Clamp(limit, 1, MaxLimit);

        var recentPlays = await _context.TrackPlays
            .Where(p => p.UserId == userId)
            .Where(PlayCounting.Counted)
            .OrderByDescending(p => p.PlayedAt)
            .Take(SeedPlayWindow)
            .Select(p => new { p.Track.AlbumId, p.PlayedAt })
            .ToListAsync();

        if (recentPlays.Count == 0)
            return new List<AlbumRecommendationDto>();

        // Every play adds to its album's weight, halving every RecencyHalfLifeDays:
        // albums played often and lately weigh the most.
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var seeds = recentPlays
            .GroupBy(p => p.AlbumId)
            .Select(g => new SeedAlbum(g.Key, g.Sum(p =>
                Math.Pow(0.5, Math.Max(0, (now - p.PlayedAt).TotalDays) / RecencyHalfLifeDays))))
            .OrderByDescending(s => s.Weight)
            .Take(MaxSeedAttempts)
            .ToList();

        var playedAlbumIds = (await _context.TrackPlays
                .Where(p => p.UserId == userId)
                .Where(PlayCounting.Counted)
                .Select(p => p.Track.AlbumId)
                .Distinct()
                .ToListAsync())
            .ToHashSet();

        var candidates = new Dictionary<Guid, Candidate>();
        double totalSeedWeight = 0;
        var seedsUsed = 0;

        foreach (var seed in seeds)
        {
            if (seedsUsed == MaxSeedAlbums)
                break;

            var similarAlbums = await GetSimilarAlbums(seed.AlbumId);
            if (similarAlbums.Count == 0)
                continue; // no embeddings for this album (yet)

            seedsUsed++;
            totalSeedWeight += seed.Weight;

            foreach (var similar in similarAlbums)
            {
                if (playedAlbumIds.Contains(similar.Album.Id))
                    continue;

                if (!candidates.TryGetValue(similar.Album.Id, out var candidate))
                {
                    candidate = new Candidate(similar.Album);
                    candidates[similar.Album.Id] = candidate;
                }

                candidate.Score += seed.Weight * similar.SimilarityPercentage / 100.0;
                candidate.BestSimilarity = Math.Max(candidate.BestSimilarity, similar.SimilarityPercentage);
            }
        }

        // Albums similar to several heavily played seeds rank first; the percentage shown is the
        // album's closest match to any one seed, so the similarity label stays meaningful.
        return candidates.Values
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.BestSimilarity)
            .Take(limit)
            .Select(c => new AlbumRecommendationDto
            {
                Album = c.Album,
                SimilarityPercentage = c.BestSimilarity,
            })
            .ToList();
    }

    public async Task<PaginatedQuery<PlayedTrackDto>?> GetMostPlayedTracksByArtist(Guid userId, Guid artistId, int offset, int limit)
    {
        if (!await _context.Artists.AnyAsync(a => a.Id == artistId))
            return null;

        offset = Math.Max(0, offset);
        limit = Math.Clamp(limit, 1, MaxLimit);

        var trackPlayCounts = _context.TrackPlays
            .Where(p => p.UserId == userId && p.Track.Artists.Any(a => a.ArtistId == artistId))
            .Where(PlayCounting.Counted)
            .GroupBy(p => p.TrackId)
            .Select(g => new { TrackId = g.Key, PlayCount = g.Count(), LastPlayedAt = g.Max(p => p.PlayedAt) });

        var totalRecords = await trackPlayCounts.CountAsync();
        var page = await trackPlayCounts
            .OrderByDescending(t => t.PlayCount)
            .ThenByDescending(t => t.LastPlayedAt)
            .ThenBy(t => t.TrackId)
            .Skip(offset)
            .Take(limit)
            .ToListAsync();

        var trackIds = page.Select(t => t.TrackId).ToList();
        var tracks = await _context.Tracks
            .Where(t => trackIds.Contains(t.Id))
            .ProjectToTrackDto()
            .ToDictionaryAsync(t => t.Id);

        await _albumMappingHelper.MapAlbums(tracks.Values.Select(t => t.Album));
        await _favoritedMappingHelper.MapFavoritedToTracks(tracks.Values);

        var data = page
            .Where(t => tracks.ContainsKey(t.TrackId))
            .Select(t => new PlayedTrackDto
            {
                Track = tracks[t.TrackId],
                PlayCount = t.PlayCount,
                LastPlayedAt = t.LastPlayedAt,
            })
            .ToList();

        return new PaginatedQuery<PlayedTrackDto>
        {
            TotalRecords = totalRecords,
            ResultCount = data.Count,
            AvailableRecords = Math.Max(0, totalRecords - (offset + page.Count)),
            Data = data,
        };
    }

    /// <summary>
    /// Recommendations for one album, sharing the cache of GET api/albums/{albumId}/recommendations.
    /// </summary>
    private async Task<List<AlbumRecommendationDto>> GetSimilarAlbums(Guid albumId)
    {
        var cacheKey = AlbumRecommendationsCacheKey(albumId);
        if (_memoryCache.TryGetValue<List<AlbumRecommendationDto>>(cacheKey, out var cached) && cached != null)
            return cached;

        var recommendations = await _libraryService.GetRecommendationsForAlbum(albumId);
        if (recommendations.Count > 0)
        {
            _memoryCache.Set(cacheKey, recommendations, new MemoryCacheEntryOptions
            {
                SlidingExpiration = TimeSpan.FromHours(2),
                Size = 1
            });
        }

        return recommendations;
    }

    /// <summary>The answers hold the albums' artwork addresses, so a changed cover makes new keys.</summary>
    public static string AlbumRecommendationsCacheKey(Guid albumId) => $"album_recs:{ArtworkService.CoversChanged}:{albumId}";

    public async Task<List<SimpleAlbumDto>> GetMostPlayedAlbums(Guid userId, int limit)
    {
        var ranked = await _context.TrackPlays
            .Where(p => p.UserId == userId)
            .Where(PlayCounting.Counted)
            .Select(p => new { p.Track.AlbumId, p.PlayedAt })
            .GroupBy(p => p.AlbumId)
            .Select(g => new { AlbumId = g.Key, PlayCount = g.Count(), LastPlayedAt = g.Max(p => p.PlayedAt) })
            .OrderByDescending(a => a.PlayCount)
            .ThenByDescending(a => a.LastPlayedAt)
            .ThenBy(a => a.AlbumId)
            .Take(limit)
            .ToListAsync();

        var albumIds = ranked.Select(a => a.AlbumId).ToList();
        var albums = await _context.Albums
            .Where(a => albumIds.Contains(a.Id))
            .ProjectToSimpleAlbumDto()
            .ToDictionaryAsync(a => a.Id);
        var ordered = albumIds.Where(albums.ContainsKey).Select(id => albums[id]).ToList();
        await _albumMappingHelper.MapAlbums(ordered);
        return ordered;
    }

    private record RecentEntry(Guid? PlaylistId, Guid? AlbumId, DateTime LastPlayedAt);

    public async Task<List<RecentlyPlayedDto>> GetRecentlyPlayed(Guid userId, int limit)
    {
        // A play from a playlist counts for the playlist; any other play for the track's album
        var grouped = await _context.TrackPlays
            .Where(p => p.UserId == userId)
            .Select(p => new
            {
                p.PlaylistId,
                AlbumId = p.PlaylistId == null ? (Guid?)p.Track.AlbumId : null,
                p.PlayedAt,
            })
            .GroupBy(p => new { p.PlaylistId, p.AlbumId })
            .Select(g => new { g.Key.PlaylistId, g.Key.AlbumId, LastPlayedAt = g.Max(p => p.PlayedAt) })
            .OrderByDescending(e => e.LastPlayedAt)
            .Take(limit)
            .ToListAsync();
        var entries = grouped.Select(e => new RecentEntry(e.PlaylistId, e.AlbumId, e.LastPlayedAt)).ToList();

        var albumIds = entries.Where(e => e.AlbumId != null).Select(e => e.AlbumId!.Value).ToList();
        var albums = await _context.Albums
            .Where(a => albumIds.Contains(a.Id))
            .Select(a => new
            {
                a.Id,
                a.Name,
                Artists = a.ArtistLinks
                    .Where(l => l.ArtistWithRole.Role == ArtistRole.Main)
                    .OrderBy(l => l.AppearanceOrder)
                    .Select(l => l.ArtistWithRole.Artist.Name)
                    .ToList(),
            })
            .ToDictionaryAsync(a => a.Id);
        var albumArtworks = await PlaylistArtwork.ByAlbum(_context, albumIds);

        var playlistIds = entries.Where(e => e.PlaylistId != null).Select(e => e.PlaylistId!.Value).ToList();
        var playlistNames = await _context.Playlists
            .Where(p => playlistIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name);
        var mosaics = await PlaylistArtwork.Mosaics(_context, playlistIds);

        var recent = new List<RecentlyPlayedDto>();
        foreach (var entry in entries)
        {
            if (entry.PlaylistId is { } playlistId && playlistNames.TryGetValue(playlistId, out var playlistName))
            {
                recent.Add(new RecentlyPlayedDto
                {
                    Kind = RecentlyPlayedKind.Playlist,
                    Id = playlistId,
                    Name = playlistName,
                    Subtitle = "Playlist",
                    Artworks = mosaics.GetValueOrDefault(playlistId, []),
                    LastPlayedAt = entry.LastPlayedAt,
                });
            }
            else if (entry.AlbumId is { } albumId && albums.TryGetValue(albumId, out var album))
            {
                recent.Add(new RecentlyPlayedDto
                {
                    Kind = RecentlyPlayedKind.Album,
                    Id = albumId,
                    Name = album.Name,
                    Subtitle = string.Join(", ", album.Artists),
                    Artworks = albumArtworks.TryGetValue(albumId, out var artwork) ? [artwork] : [],
                    LastPlayedAt = entry.LastPlayedAt,
                });
            }
        }

        return recent;
    }
}
