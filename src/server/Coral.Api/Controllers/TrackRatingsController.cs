using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// The signed-in user's Like and Dislike on recommended tracks, for the seed each was recommended from. They change no
/// ranking yet. Hiding a track is a separate list (excluded-tracks).
/// </summary>
[Route("api/recommendations/ratings")]
[ApiController]
[Authorize]
public class TrackRatingsController : ControllerBase
{
    private readonly ITrackRatingService _ratings;

    public TrackRatingsController(ITrackRatingService ratings)
    {
        _ratings = ratings;
    }

    [HttpGet]
    [EndpointSummary("The user's ratings, newest first. Pass seedTrackId or playlistId for one seed's ratings.")]
    [ProducesResponseType<List<TrackRatingDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<TrackRatingDto>>> TrackRatings([FromQuery] Guid? seedTrackId, [FromQuery] Guid? playlistId) =>
        Ok(await _ratings.List(seedTrackId, playlistId));

    [HttpPut("{trackId}")]
    [EndpointSummary("Likes or dislikes a track for the seed it was recommended from. Rating again replaces the old rating.")]
    [ProducesResponseType<TrackRatingDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TrackRatingDto>> RateTrack(Guid trackId, SetTrackRatingDto rating)
    {
        var result = await _ratings.Set(trackId, rating);
        return result.Outcome switch
        {
            TrackRatingOutcome.Done => Ok(result.Rating),
            TrackRatingOutcome.BadContext => BadRequest(new ApiError("Choose a seed track or a playlist.")),
            TrackRatingOutcome.SeedTrackNotFound => NotFound(new ApiError("Seed track not found.")),
            TrackRatingOutcome.PlaylistNotFound => NotFound(new ApiError("Playlist not found.")),
            _ => NotFound(new ApiError("Track not found.")),
        };
    }

    [HttpDelete("{trackId}")]
    [EndpointSummary("Removes the rating of a track for one seed.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ClearTrackRating(Guid trackId, [FromQuery] Guid? seedTrackId, [FromQuery] Guid? playlistId) =>
        await _ratings.Clear(trackId, seedTrackId, playlistId) switch
        {
            RatingClearResult.Done => Ok(),
            RatingClearResult.BadContext => BadRequest(new ApiError("Choose a seed track or a playlist.")),
            _ => NotFound(new ApiError("No rating to remove.")),
        };
}
