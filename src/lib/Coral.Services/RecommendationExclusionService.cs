using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>
/// The signed-in user's tracks that never show up in their recommendations. The filter itself is in
/// <see cref="LibraryService.GetRecommendationsForTracks"/>, which every track recommendation goes through.
/// </summary>
public interface IRecommendationExclusionService
{
    /// <summary>NotFound when no track has that id. Excluding twice is Done both times.</summary>
    Task<ExclusionResult> Add(Guid trackId);

    /// <summary>NotFound when the track isn't excluded.</summary>
    Task<ExclusionResult> Remove(Guid trackId);

    /// <summary>Newest first.</summary>
    Task<List<ExcludedTrackDto>> List();
}

public enum ExclusionResult
{
    Done,
    NotFound,
}

public class RecommendationExclusionService : IRecommendationExclusionService
{
    private readonly CoralDbContext _context;
    private readonly IFavoritedMappingHelper _favoritedMappingHelper;

    public RecommendationExclusionService(CoralDbContext context, IFavoritedMappingHelper favoritedMappingHelper)
    {
        _context = context;
        _favoritedMappingHelper = favoritedMappingHelper;
    }

    private Guid UserId => _context.CurrentUserId
        ?? throw new InvalidOperationException("Hiding tracks from recommendations needs a signed-in user.");

    public async Task<ExclusionResult> Add(Guid trackId)
    {
        if (!await _context.Tracks.AnyAsync(t => t.Id == trackId))
            return ExclusionResult.NotFound;
        if (await _context.ExcludedTracks.AnyAsync(e => e.TrackId == trackId))
            return ExclusionResult.Done;

        await _context.ExcludedTracks.AddAsync(new ExcludedTrack { TrackId = trackId, UserId = UserId, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });
        await _context.SaveChangesAsync();
        return ExclusionResult.Done;
    }

    public async Task<ExclusionResult> Remove(Guid trackId)
    {
        var removed = await _context.ExcludedTracks.Where(e => e.TrackId == trackId).ExecuteDeleteAsync();
        return removed > 0 ? ExclusionResult.Done : ExclusionResult.NotFound;
    }

    public async Task<List<ExcludedTrackDto>> List()
    {
        var excluded = await _context.ExcludedTracks
            .Select(e => new { e.TrackId, e.CreatedAt })
            .ToListAsync();
        var ids = excluded.Select(e => e.TrackId).ToList();
        var tracks = await _context.Tracks
            .Where(t => ids.Contains(t.Id))
            .ProjectToSimpleTrackDto()
            .ToDictionaryAsync(t => t.Id);
        var artworks = await PlaylistArtwork.ByAlbum(_context, tracks.Values.Select(t => t.Album.Id).Distinct());
        await _favoritedMappingHelper.MapFavoritedToTracks(tracks.Values);

        return excluded
            .Where(e => tracks.ContainsKey(e.TrackId))
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => new ExcludedTrackDto
            {
                Track = tracks[e.TrackId],
                Artworks = artworks.GetValueOrDefault(tracks[e.TrackId].Album.Id),
                ExcludedAt = e.CreatedAt,
            })
            .ToList();
    }
}
