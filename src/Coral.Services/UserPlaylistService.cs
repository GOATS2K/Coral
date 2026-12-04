using AutoMapper;
using AutoMapper.QueryableExtensions;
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

    /// <summary>Tracks like the playlist's that aren't in it, most shared first. Null when the playlist isn't found.</summary>
    Task<List<SimpleTrackDto>?> GetRecommendations(Guid userId, Guid playlistId);
}

public class UserPlaylistService : IUserPlaylistService
{
    private const int MosaicSize = 4;
    private const int RecommendationSeeds = 10;
    private const int RecommendationLimit = 50;

    private readonly CoralDbContext _context;
    private readonly IMapper _mapper;
    private readonly ILibraryService _libraryService;
    private readonly IFavoritedMappingHelper _favoritedMappingHelper;

    public UserPlaylistService(
        CoralDbContext context,
        IMapper mapper,
        ILibraryService libraryService,
        IFavoritedMappingHelper favoritedMappingHelper)
    {
        _context = context;
        _mapper = mapper;
        _libraryService = libraryService;
        _favoritedMappingHelper = favoritedMappingHelper;
    }

    private IQueryable<Playlist> Owned(Guid userId) =>
        _context.Playlists.Where(p => p.UserId == userId && p.Type == PlaylistType.Normal);

    public async Task<List<PlaylistSummaryDto>> GetPlaylists(Guid userId)
    {
        var playlists = await Owned(userId)
            .OrderByDescending(p => p.UpdatedAt)
            .ProjectTo<PlaylistSummaryDto>(_mapper.ConfigurationProvider)
            .ToListAsync();
        await FillMosaics(playlists);
        return playlists;
    }

    public async Task<PlaylistDto?> GetPlaylist(Guid userId, Guid playlistId)
    {
        var playlist = await Owned(userId)
            .Where(p => p.Id == playlistId)
            .ProjectTo<PlaylistDto>(_mapper.ConfigurationProvider)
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

    public async Task<List<SimpleTrackDto>?> GetRecommendations(Guid userId, Guid playlistId)
    {
        var playlist = await GetPlaylist(userId, playlistId);
        if (playlist == null)
        {
            return null;
        }

        // Seeded by the last tracks added; a track scores once per seed that recommends it
        var inPlaylist = playlist.Tracks.Select(t => t.Track.Id).ToHashSet();
        var songsInPlaylist = playlist.Tracks.Select(t => LibraryService.SongKey(t.Track)).ToHashSet();
        var seeds = playlist.Tracks
            .OrderByDescending(t => t.AddedAt)
            .Select(t => t.Track.Id)
            .Distinct()
            .Take(RecommendationSeeds)
            .ToList();

        var candidates = new Dictionary<Guid, Candidate>();
        foreach (var seed in seeds)
        {
            var recommendations = await _libraryService.GetRecommendationsForTrack(seed);
            for (var rank = 0; rank < recommendations.Count; rank++)
            {
                var track = recommendations[rank];
                if (inPlaylist.Contains(track.Id) || songsInPlaylist.Contains(LibraryService.SongKey(track)))
                {
                    continue;
                }

                candidates[track.Id] = candidates.TryGetValue(track.Id, out var seen)
                    ? new Candidate(track, seen.Seeds + 1, Math.Min(seen.BestRank, rank))
                    : new Candidate(track, 1, rank);
            }
        }

        var songs = new HashSet<string>();
        return candidates.Values
            .OrderByDescending(c => c.Seeds)
            .ThenBy(c => c.BestRank)
            .Select(c => c.Track)
            .Where(t => songs.Add(LibraryService.SongKey(t)))
            .Take(RecommendationLimit)
            .ToList();
    }

    /// <summary>A recommended track: how many seeds recommended it, and its best place in their lists.</summary>
    private record Candidate(SimpleTrackDto Track, int Seeds, int BestRank);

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

    /// <summary>Fills each playlist's mosaic: the artwork of its first four different albums that have artwork.</summary>
    private async Task FillMosaics(IReadOnlyCollection<PlaylistSummaryDto> playlists)
    {
        var ids = playlists.Select(p => p.Id).ToList();
        var albumsInOrder = await _context.PlaylistTracks
            .Where(pt => ids.Contains(pt.PlaylistId) && pt.Track.Album.Artwork != null)
            .OrderBy(pt => pt.Position)
            .Select(pt => new { pt.PlaylistId, pt.Track.AlbumId })
            .ToListAsync();
        var mosaicAlbums = albumsInOrder
            .GroupBy(a => a.PlaylistId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.AlbumId).Distinct().Take(MosaicSize).ToList());

        var artworks = await ArtworksByAlbum(mosaicAlbums.Values.SelectMany(a => a));
        foreach (var playlist in playlists)
        {
            playlist.Artworks = mosaicAlbums.GetValueOrDefault(playlist.Id, [])
                .Select(albumId => artworks[albumId])
                .ToList();
        }
    }

    private async Task<Dictionary<Guid, ArtworkDto>> ArtworksByAlbum(IEnumerable<Guid> albumIds)
    {
        var ids = albumIds.Distinct().ToList();
        var artworks = await _context.Artworks
            .Where(a => ids.Contains(a.AlbumId))
            .ToListAsync();
        return artworks
            .GroupBy(a => a.AlbumId)
            .ToDictionary(g => g.Key, g => _mapper.Map<ArtworkDto>(g.First()));
    }
}
