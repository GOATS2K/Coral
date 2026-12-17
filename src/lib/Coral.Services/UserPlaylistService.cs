using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

public enum PlaylistOutcome
{
    Done,

    /// <summary>No such playlist, entry or track for this user.</summary>
    NotFound,

    /// <summary>A track id that isn't in the library.</summary>
    UnknownTracks,

    /// <summary>A position outside the playlist.</summary>
    BadPosition,

    /// <summary>An empty name.</summary>
    BadName,
}

public record PlaylistResult(PlaylistOutcome Outcome, PlaylistDto? Playlist = null);

/// <summary>The signed-in user's own playlists. Another user's playlist is treated as missing.</summary>
public interface IUserPlaylistService
{
    Task<List<PlaylistSummaryDto>> GetPlaylists(Guid userId);
    Task<PlaylistDto?> GetPlaylist(Guid userId, Guid playlistId);
    Task<PlaylistResult> CreatePlaylist(Guid userId, CreatePlaylistRequest request);
    Task<PlaylistResult> UpdatePlaylist(Guid userId, Guid playlistId, UpdatePlaylistRequest request);
    Task<bool> DeletePlaylist(Guid userId, Guid playlistId);
    Task<PlaylistResult> AddTracks(Guid userId, Guid playlistId, AddPlaylistTracksRequest request);
    Task<PlaylistResult> RemoveTrack(Guid userId, Guid playlistId, Guid playlistTrackId);
    Task<PlaylistResult> MoveTrack(Guid userId, Guid playlistId, Guid playlistTrackId, int position);

    /// <summary>
    /// Tracks like the playlist's that aren't in it, drawn at random from the best matches. The same
    /// <paramref name="seed"/> on the same library gives the same list; without one each call draws a new list.
    /// Null when the playlist isn't found.
    /// </summary>
    Task<List<SimpleTrackDto>?> GetRecommendations(Guid userId, Guid playlistId, int? seed = null);
}

public class UserPlaylistService : IUserPlaylistService
{
    /// <summary>How many playlist tracks seed the embedding search (<see cref="PlaylistRecommendationScorer.ChooseSeeds"/>).</summary>
    private const int RecommendationSeeds = 20;
    private const int RecommendationLimit = 50;

    private readonly CoralDbContext _context;
    private readonly ILibraryService _libraryService;
    private readonly IFavoritedMappingHelper _favoritedMappingHelper;

    public UserPlaylistService(
        CoralDbContext context,
        ILibraryService libraryService,
        IFavoritedMappingHelper favoritedMappingHelper)
    {
        _context = context;
        _libraryService = libraryService;
        _favoritedMappingHelper = favoritedMappingHelper;
    }

    private IQueryable<Playlist> Owned(Guid userId) =>
        _context.Playlists.Where(p => p.UserId == userId && p.Type == PlaylistType.Normal);

    public async Task<List<PlaylistSummaryDto>> GetPlaylists(Guid userId)
    {
        var playlists = await Owned(userId)
            .OrderByDescending(p => p.UpdatedAt)
            .ProjectToPlaylistSummaryDto()
            .ToListAsync();
        await FillMosaics(playlists);
        return playlists;
    }

    public async Task<PlaylistDto?> GetPlaylist(Guid userId, Guid playlistId)
    {
        var playlist = await Owned(userId)
            .Where(p => p.Id == playlistId)
            .ProjectToPlaylistDto()
            .FirstOrDefaultAsync();
        if (playlist == null)
        {
            return null;
        }

        await FillMosaics([playlist]);
        var albumArtworks = await ArtworksByAlbum(playlist.Tracks.Select(t => t.Track.Album.Id));
        foreach (var entry in playlist.Tracks)
        {
            entry.Artworks = albumArtworks.GetValueOrDefault(entry.Track.Album.Id);
        }
        await _favoritedMappingHelper.MapFavoritedToTracks(playlist.Tracks.Select(t => t.Track).ToList());
        return playlist;
    }

    public async Task<PlaylistResult> CreatePlaylist(Guid userId, CreatePlaylistRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return new PlaylistResult(PlaylistOutcome.BadName);
        }

        var trackIds = request.TrackIds ?? [];
        if (!await AllTracksExist(trackIds))
        {
            return new PlaylistResult(PlaylistOutcome.UnknownTracks);
        }

        var now = DateTime.UtcNow;
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            Type = PlaylistType.Normal,
            UserId = userId,
            CreatedAt = now,
            UpdatedAt = now,
            Tracks = trackIds.Select((trackId, i) => NewEntry(trackId, i, now)).ToList(),
        };
        _context.Playlists.Add(playlist);
        await _context.SaveChangesAsync();
        return await Result(userId, playlist.Id);
    }

    public async Task<PlaylistResult> UpdatePlaylist(Guid userId, Guid playlistId, UpdatePlaylistRequest request)
    {
        var playlist = await Owned(userId).FirstOrDefaultAsync(p => p.Id == playlistId);
        if (playlist == null)
        {
            return new PlaylistResult(PlaylistOutcome.NotFound);
        }

        if (request.Name != null)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return new PlaylistResult(PlaylistOutcome.BadName);
            }
            playlist.Name = request.Name.Trim();
        }

        if (request.Description != null)
        {
            playlist.Description = request.Description.Trim();
        }

        playlist.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return await Result(userId, playlistId);
    }

    public async Task<bool> DeletePlaylist(Guid userId, Guid playlistId)
    {
        return await Owned(userId).Where(p => p.Id == playlistId).ExecuteDeleteAsync() > 0;
    }

    public async Task<PlaylistResult> AddTracks(Guid userId, Guid playlistId, AddPlaylistTracksRequest request)
    {
        var playlist = await Owned(userId).FirstOrDefaultAsync(p => p.Id == playlistId);
        if (playlist == null)
        {
            return new PlaylistResult(PlaylistOutcome.NotFound);
        }

        if (!await AllTracksExist(request.TrackIds))
        {
            return new PlaylistResult(PlaylistOutcome.UnknownTracks);
        }

        var count = await _context.PlaylistTracks.CountAsync(pt => pt.PlaylistId == playlistId);
        var position = request.Position ?? count;
        if (position < 0 || position > count)
        {
            return new PlaylistResult(PlaylistOutcome.BadPosition);
        }

        // Make room, then add the tracks in the order given
        await using var transaction = await _context.Database.BeginTransactionAsync();
        await _context.PlaylistTracks
            .Where(pt => pt.PlaylistId == playlistId && pt.Position >= position)
            .ExecuteUpdateAsync(set => set.SetProperty(pt => pt.Position, pt => pt.Position + request.TrackIds.Count));

        var now = DateTime.UtcNow;
        _context.PlaylistTracks.AddRange(request.TrackIds.Select((trackId, i) =>
        {
            var entry = NewEntry(trackId, position + i, now);
            entry.PlaylistId = playlistId;
            return entry;
        }));
        playlist.UpdatedAt = now;
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        return await Result(userId, playlistId);
    }

    public async Task<PlaylistResult> RemoveTrack(Guid userId, Guid playlistId, Guid playlistTrackId)
    {
        var playlist = await Owned(userId).FirstOrDefaultAsync(p => p.Id == playlistId);
        var entry = await _context.PlaylistTracks
            .FirstOrDefaultAsync(pt => pt.Id == playlistTrackId && pt.PlaylistId == playlistId);
        if (playlist == null || entry == null)
        {
            return new PlaylistResult(PlaylistOutcome.NotFound);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        _context.PlaylistTracks.Remove(entry);
        playlist.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        await _context.PlaylistTracks
            .Where(pt => pt.PlaylistId == playlistId && pt.Position > entry.Position)
            .ExecuteUpdateAsync(set => set.SetProperty(pt => pt.Position, pt => pt.Position - 1));
        await transaction.CommitAsync();
        return await Result(userId, playlistId);
    }

    public async Task<PlaylistResult> MoveTrack(Guid userId, Guid playlistId, Guid playlistTrackId, int position)
    {
        var playlist = await Owned(userId).FirstOrDefaultAsync(p => p.Id == playlistId);
        var entry = await _context.PlaylistTracks
            .FirstOrDefaultAsync(pt => pt.Id == playlistTrackId && pt.PlaylistId == playlistId);
        if (playlist == null || entry == null)
        {
            return new PlaylistResult(PlaylistOutcome.NotFound);
        }

        var count = await _context.PlaylistTracks.CountAsync(pt => pt.PlaylistId == playlistId);
        if (position < 0 || position >= count)
        {
            return new PlaylistResult(PlaylistOutcome.BadPosition);
        }

        var from = entry.Position;
        if (from != position)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            if (position < from)
            {
                await _context.PlaylistTracks
                    .Where(pt => pt.PlaylistId == playlistId && pt.Position >= position && pt.Position < from)
                    .ExecuteUpdateAsync(set => set.SetProperty(pt => pt.Position, pt => pt.Position + 1));
            }
            else
            {
                await _context.PlaylistTracks
                    .Where(pt => pt.PlaylistId == playlistId && pt.Position > from && pt.Position <= position)
                    .ExecuteUpdateAsync(set => set.SetProperty(pt => pt.Position, pt => pt.Position - 1));
            }

            entry.Position = position;
            playlist.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return await Result(userId, playlistId);
    }

    public async Task<List<SimpleTrackDto>?> GetRecommendations(Guid userId, Guid playlistId, int? seed = null)
    {
        // Only the entries: the page's mosaics, artwork and favourites aren't needed here
        var playlist = await Owned(userId)
            .Where(p => p.Id == playlistId)
            .Select(p => new
            {
                // In playlist order: tracks added at the same moment keep it as seeds
                Entries = p.Tracks.OrderBy(t => t.Position).Select(t => new PlaylistEntry(t.TrackId, t.CreatedAt)).ToList(),
            })
            .FirstOrDefaultAsync();
        if (playlist == null)
        {
            return null;
        }

        var random = new Random(seed ?? Random.Shared.Next());
        var newestFirst = playlist.Entries
            .OrderByDescending(t => t.AddedAt)
            .Select(t => t.TrackId)
            .Distinct()
            .ToList();
        var seeds = PlaylistRecommendationScorer.ChooseSeeds(newestFirst, RecommendationSeeds, random);

        // The embedding search finds the candidates: the merged pools, most seeds first, then best rank
        var poolsBySeed = await _libraryService.GetRecommendationPools(seeds);
        var merged = new Dictionary<Guid, PoolEntry>();
        foreach (var pool in seeds.Select(s => poolsBySeed.GetValueOrDefault(s, [])))
        {
            for (var rank = 0; rank < pool.Count; rank++)
            {
                var id = pool[rank];
                merged[id] = merged.TryGetValue(id, out var seen)
                    ? new PoolEntry(id, seen.Seeds + 1, Math.Min(seen.BestRank, rank))
                    : new PoolEntry(id, 1, rank);
            }
        }

        var inPlaylist = newestFirst.ToHashSet();
        var tracks = await _libraryService.GetMoodFeatures(inPlaylist.Concat(merged.Keys));
        var playlistTracks = inPlaylist.Where(tracks.ContainsKey).Select(id => tracks[id]).ToList();
        var songsInPlaylist = playlistTracks.Select(t => PlaylistRecommendationScorer.SongKey(t.Title)).ToHashSet();

        var candidates = merged.Values
            .OrderByDescending(c => c.Seeds)
            .ThenBy(c => c.BestRank)
            .Where(c => !inPlaylist.Contains(c.TrackId) && tracks.ContainsKey(c.TrackId))
            .Select(c => tracks[c.TrackId])
            .Select((t, rank) => new PlaylistCandidate(t.Id, t.AlbumId, t.MainArtistIds,
                PlaylistRecommendationScorer.SongKey(t.Title), t.Features, rank))
            .Where(c => !songsInPlaylist.Contains(c.SongKey))
            .ToList();
        if (candidates.Count == 0)
        {
            return [];
        }

        // Re-ranked by BPM, mood and key, then drawn
        var scored = PlaylistRecommendationScorer.Score(
            new PlaylistProfile(playlistTracks.Select(t => t.Features).ToList()),
            await _libraryService.GetFeatureSpread(),
            candidates);
        var picks = PlaylistRecommendationScorer.Pick(scored, RecommendationLimit, random);

        var dtos = await _libraryService.GetTracksById(picks);
        return picks.Where(dtos.ContainsKey).Select(id => dtos[id]).ToList();
    }

    private record PlaylistEntry(Guid TrackId, DateTime AddedAt);

    /// <summary>A track from the seeds' pools: how many seeds listed it, and its best place in their lists.</summary>
    private record PoolEntry(Guid TrackId, int Seeds, int BestRank);

    private static PlaylistTrack NewEntry(Guid trackId, int position, DateTime now) => new()
    {
        Id = Guid.NewGuid(),
        TrackId = trackId,
        Position = position,
        CreatedAt = now,
        UpdatedAt = now,
    };

    private async Task<bool> AllTracksExist(List<Guid> trackIds)
    {
        var distinct = trackIds.Distinct().ToList();
        return await _context.Tracks.CountAsync(t => distinct.Contains(t.Id)) == distinct.Count;
    }

    private async Task<PlaylistResult> Result(Guid userId, Guid playlistId)
    {
        _context.ChangeTracker.Clear();
        return new PlaylistResult(PlaylistOutcome.Done, await GetPlaylist(userId, playlistId));
    }

    private async Task FillMosaics(IReadOnlyCollection<PlaylistSummaryDto> playlists)
    {
        var mosaics = await PlaylistArtwork.Mosaics(_context, playlists.Select(p => p.Id).ToList());
        foreach (var playlist in playlists)
        {
            playlist.Artworks = mosaics.GetValueOrDefault(playlist.Id, []);
        }
    }

    private Task<Dictionary<Guid, ArtworkDto>> ArtworksByAlbum(IEnumerable<Guid> albumIds) =>
        PlaylistArtwork.ByAlbum(_context, albumIds);
}
