using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>
/// The signed-in user's Like and Dislike on recommended tracks, one per track and seed (a seed track or a playlist).
/// They change no ranking yet: later tasks read them. Separate from hiding a track (<see cref="IRecommendationExclusionService"/>).
/// </summary>
public interface ITrackRatingService
{
    /// <summary>Rates the track for its seed. Rating again for the same seed replaces the old rating.</summary>
    Task<TrackRatingResult> Set(Guid trackId, SetTrackRatingDto rating);

    /// <summary>Removes the rating for this track and seed. NotFound when there is none.</summary>
    Task<RatingClearResult> Clear(Guid trackId, Guid? seedTrackId, Guid? playlistId);

    /// <summary>Newest first; only one seed's ratings when a seed track or playlist is given.</summary>
    Task<List<TrackRatingDto>> List(Guid? seedTrackId = null, Guid? playlistId = null);
}

public enum TrackRatingOutcome
{
    Done,
    TrackNotFound,
    SeedTrackNotFound,
    PlaylistNotFound,
    /// <summary>Both or neither of the seed track and the playlist were given.</summary>
    BadContext,
}

public record TrackRatingResult(TrackRatingOutcome Outcome, TrackRatingDto? Rating = null);

public enum RatingClearResult
{
    Done,
    NotFound,
    BadContext,
}

public class TrackRatingService : ITrackRatingService
{
    private readonly CoralDbContext _context;
    private readonly IFavoritedMappingHelper _favoritedMappingHelper;

    public TrackRatingService(CoralDbContext context, IFavoritedMappingHelper favoritedMappingHelper)
    {
        _context = context;
        _favoritedMappingHelper = favoritedMappingHelper;
    }

    private Guid UserId => _context.CurrentUserId
        ?? throw new InvalidOperationException("Rating tracks needs a signed-in user.");

    private static bool OneContext(Guid? seedTrackId, Guid? playlistId) => seedTrackId.HasValue != playlistId.HasValue;

    private IQueryable<TrackRating> ForContext(Guid trackId, Guid? seedTrackId, Guid? playlistId) =>
        _context.TrackRatings.Where(r => r.TrackId == trackId
            && (seedTrackId.HasValue ? r.SeedTrackId == seedTrackId : r.SeedPlaylistId == playlistId));

    public async Task<TrackRatingResult> Set(Guid trackId, SetTrackRatingDto rating)
    {
        if (!OneContext(rating.SeedTrackId, rating.PlaylistId))
            return new(TrackRatingOutcome.BadContext);
        if (!await _context.Tracks.AnyAsync(t => t.Id == trackId))
            return new(TrackRatingOutcome.TrackNotFound);
        if (rating.SeedTrackId is { } seed && !await _context.Tracks.AnyAsync(t => t.Id == seed))
            return new(TrackRatingOutcome.SeedTrackNotFound);
        if (rating.PlaylistId is { } pid && !await _context.Playlists.AnyAsync(p => p.Id == pid && p.UserId == UserId))
            return new(TrackRatingOutcome.PlaylistNotFound);

        try
        {
            await Upsert(trackId, rating);
        }
        catch (DbUpdateException)
        {
            // Another request made the same rating between our read and our insert (the unique index caught it):
            // update the row it made.
            _context.ChangeTracker.Clear();
            await Upsert(trackId, rating);
        }

        var saved = await List(rating.SeedTrackId, rating.PlaylistId, trackId);
        return new(TrackRatingOutcome.Done, saved.Single());
    }

    private async Task Upsert(Guid trackId, SetTrackRatingDto rating)
    {
        var now = DateTime.UtcNow;
        var existing = await ForContext(trackId, rating.SeedTrackId, rating.PlaylistId).FirstOrDefaultAsync();
        if (existing == null)
        {
            existing = new TrackRating
            {
                TrackId = trackId, UserId = UserId,
                SeedTrackId = rating.SeedTrackId, SeedPlaylistId = rating.PlaylistId,
                CreatedAt = now,
            };
            await _context.TrackRatings.AddAsync(existing);
        }
        existing.Rating = rating.Rating;
        existing.Source = rating.Source;
        existing.UpdatedAt = now;
        await _context.SaveChangesAsync();
    }

    public async Task<RatingClearResult> Clear(Guid trackId, Guid? seedTrackId, Guid? playlistId)
    {
        if (!OneContext(seedTrackId, playlistId))
            return RatingClearResult.BadContext;
        var removed = await ForContext(trackId, seedTrackId, playlistId).ExecuteDeleteAsync();
        return removed > 0 ? RatingClearResult.Done : RatingClearResult.NotFound;
    }

    public Task<List<TrackRatingDto>> List(Guid? seedTrackId = null, Guid? playlistId = null) =>
        List(seedTrackId, playlistId, null);

    private async Task<List<TrackRatingDto>> List(Guid? seedTrackId, Guid? playlistId, Guid? trackId)
    {
        var query = _context.TrackRatings.AsQueryable();
        if (seedTrackId.HasValue) query = query.Where(r => r.SeedTrackId == seedTrackId);
        if (playlistId.HasValue) query = query.Where(r => r.SeedPlaylistId == playlistId);
        if (trackId.HasValue) query = query.Where(r => r.TrackId == trackId);
        var ratings = await query
            .OrderByDescending(r => r.UpdatedAt)
            .Select(r => new
            {
                r.TrackId, r.Rating, r.Source, r.SeedTrackId, r.UpdatedAt,
                Playlist = r.SeedPlaylist == null ? null : new RatingPlaylistDto(r.SeedPlaylist.Id, r.SeedPlaylist.Name),
            })
            .ToListAsync();

        var ids = ratings.Select(r => r.TrackId)
            .Concat(ratings.Where(r => r.SeedTrackId.HasValue).Select(r => r.SeedTrackId!.Value))
            .Distinct().ToList();
        var tracks = await _context.Tracks
            .Where(t => ids.Contains(t.Id))
            .ProjectToSimpleTrackDto()
            .ToDictionaryAsync(t => t.Id);
        var artworks = await PlaylistArtwork.ByAlbum(_context, tracks.Values.Select(t => t.Album.Id));
        await _favoritedMappingHelper.MapFavoritedToTracks(tracks.Values);

        return ratings
            .Where(r => tracks.ContainsKey(r.TrackId))
            .Select(r => new TrackRatingDto
            {
                Track = tracks[r.TrackId],
                Artworks = artworks.GetValueOrDefault(tracks[r.TrackId].Album.Id),
                Rating = r.Rating,
                Source = r.Source,
                SeedTrack = r.SeedTrackId is { } s ? tracks.GetValueOrDefault(s) : null,
                Playlist = r.Playlist,
                RatedAt = r.UpdatedAt,
            })
            .ToList();
    }
}
