using Coral.Database;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Helpers;

/// <summary>A playlist's entries whose track isn't in Coral now (TrackMemory).</summary>
public static class GoneTracks
{
    public static Task<List<GonePlaylistTrackDto>> Of(CoralDbContext context, Guid playlistId) => context.PlaylistTracks
        .Where(p => p.PlaylistId == playlistId && !context.Tracks.Any(t => t.Id == p.TrackId))
        .Join(context.RememberedTracks, p => p.TrackId, t => t.Id, (p, t) => new GonePlaylistTrackDto
        {
            Id = p.Id, TrackId = p.TrackId, Position = p.Position, AddedAt = p.CreatedAt, Title = t.Title, Artist = t.Artist,
            DurationInSeconds = t.DurationInSeconds, FileGone = t.FileGone,
        })
        .OrderBy(p => p.Position)
        .ToListAsync();
}
