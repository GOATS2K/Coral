using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

public interface IPlaylistService
{
    Task<PlaylistDto> GetLikedSongsPlaylist();
    /// <summary>False when no track has the id.</summary>
    Task<bool> AddTrackToLikedSongs(Guid trackId);
    Task RemoveTrackFromLikedSongs(Guid trackId);
    /// <summary>False when the signed-in user's Liked Songs has no entry with the id.</summary>
    Task<bool> ReorderTrack(Guid playlistTrackId, int newPosition);
    Task<HashSet<Guid>> GetLikedTrackIds();
}

public class PlaylistService : IPlaylistService
{
    private readonly CoralDbContext _context;

    public PlaylistService(CoralDbContext context)
    {
        _context = context;
    }

    /// <summary>The signed-in user, whose Liked Songs this is (every endpoint using it requires one).</summary>
    private Guid UserId => _context.CurrentUserId ?? throw new InvalidOperationException("Liked Songs needs a signed-in user.");

    private IQueryable<Playlist> LikedSongs(Guid userId) =>
        _context.Playlists.Where(p => p.Type == PlaylistType.LikedSongs && p.UserId == userId);

    private async Task<Playlist> GetOrCreateLikedSongsPlaylist()
    {
        var userId = UserId;
        var playlist = await LikedSongs(userId).FirstOrDefaultAsync();

        if (playlist == null)
        {
            playlist = new Playlist
            {
                Name = "Liked Songs",
                Description = "Your favorite tracks",
                Type = PlaylistType.LikedSongs,
                UserId = userId,
                Tracks = new List<PlaylistTrack>()
            };
            _context.Playlists.Add(playlist);
            await _context.SaveChangesAsync();
        }

        return playlist;
    }

    public async Task<PlaylistDto> GetLikedSongsPlaylist()
    {
        var playlist = await GetOrCreateLikedSongsPlaylist();
        var dto = await _context.Playlists
            .Where(p => p.Id == playlist.Id)
            .ProjectToPlaylistDto()
            .FirstOrDefaultAsync();

        if (dto == null)
        {
            return new PlaylistDto
            {
                Id = playlist.Id,
                Name = playlist.Name,
                Description = playlist.Description ?? "",
                Tracks = new List<PlaylistTrackDto>(),
                CreatedAt = playlist.CreatedAt,
                UpdatedAt = playlist.UpdatedAt
            };
        }

        foreach (var track in dto.Tracks)
        {
            track.Track.Favorited = true;
        }
        dto.Gone = await GoneTracks.Of(_context, playlist.Id);

        return dto;
    }

    public async Task<bool> AddTrackToLikedSongs(Guid trackId)
    {
        if (!await _context.Tracks.AnyAsync(t => t.Id == trackId))
            return false;

        var playlist = await GetOrCreateLikedSongsPlaylist();

        if (await _context.PlaylistTracks.AnyAsync(pt => pt.PlaylistId == playlist.Id && pt.TrackId == trackId))
            return true;

        var maxPosition = await _context.PlaylistTracks
            .Where(pt => pt.PlaylistId == playlist.Id)
            .MaxAsync(pt => (int?)pt.Position) ?? -1;

        _context.PlaylistTracks.Add(new PlaylistTrack
        {
            PlaylistId = playlist.Id,
            TrackId = trackId,
            Position = maxPosition + 1
        });
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task RemoveTrackFromLikedSongs(Guid trackId)
    {
        var playlist = await LikedSongs(UserId).FirstOrDefaultAsync();

        if (playlist == null)
            return;

        var playlistTrack = await _context.PlaylistTracks
            .FirstOrDefaultAsync(pt => pt.PlaylistId == playlist.Id && pt.TrackId == trackId);

        if (playlistTrack == null)
            return;

        var removedPosition = playlistTrack.Position;
        _context.PlaylistTracks.Remove(playlistTrack);

        await _context.PlaylistTracks
            .Where(pt => pt.PlaylistId == playlist.Id && pt.Position > removedPosition)
            .ExecuteUpdateAsync(setters => setters.SetProperty(pt => pt.Position, pt => pt.Position - 1));

        await _context.SaveChangesAsync();
    }

    public async Task<bool> ReorderTrack(Guid playlistTrackId, int newPosition)
    {
        var userId = UserId;
        var playlistTrack = await _context.PlaylistTracks
            .FirstOrDefaultAsync(pt => pt.Id == playlistTrackId
                                       && pt.Playlist.Type == PlaylistType.LikedSongs && pt.Playlist.UserId == userId);

        if (playlistTrack == null)
            return false;

        var oldPosition = playlistTrack.Position;
        if (oldPosition == newPosition)
            return true;

        var playlistId = playlistTrack.PlaylistId;

        if (newPosition < oldPosition)
        {
            await _context.PlaylistTracks
                .Where(pt => pt.PlaylistId == playlistId && pt.Position >= newPosition && pt.Position < oldPosition)
                .ExecuteUpdateAsync(setters => setters.SetProperty(pt => pt.Position, pt => pt.Position + 1));
        }
        else
        {
            await _context.PlaylistTracks
                .Where(pt => pt.PlaylistId == playlistId && pt.Position > oldPosition && pt.Position <= newPosition)
                .ExecuteUpdateAsync(setters => setters.SetProperty(pt => pt.Position, pt => pt.Position - 1));
        }

        playlistTrack.Position = newPosition;
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task<HashSet<Guid>> GetLikedTrackIds()
    {
        if (_context.CurrentUserId is not { } userId)
            return [];
        var trackIds = await _context.PlaylistTracks
            .Where(pt => pt.Playlist.Type == PlaylistType.LikedSongs && pt.Playlist.UserId == userId)
            .Select(pt => pt.TrackId)
            .ToListAsync();

        return trackIds.ToHashSet();
    }
}
