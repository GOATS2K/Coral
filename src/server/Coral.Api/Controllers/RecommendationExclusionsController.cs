using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The signed-in user's tracks that never show up in their recommendations.</summary>
[Route("api/recommendations/excluded-tracks")]
[ApiController]
[Authorize]
public class RecommendationExclusionsController : ControllerBase
{
    private readonly IRecommendationExclusionService _exclusions;

    public RecommendationExclusionsController(IRecommendationExclusionService exclusions)
    {
        _exclusions = exclusions;
    }

    [HttpGet]
    [EndpointSummary("Tracks the user hid from recommendations, newest first.")]
    [ProducesResponseType<List<ExcludedTrackDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<ExcludedTrackDto>>> ExcludedTracks() =>
        Ok(await _exclusions.List());

    [HttpPut("{trackId}")]
    [EndpointSummary("Hides a track from the user's recommendations. Hiding it twice is fine.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ExcludeTrack(Guid trackId) =>
        await _exclusions.Add(trackId) == ExclusionResult.Done
            ? Ok()
            : NotFound(new ApiError("No track has that id."));

    [HttpDelete("{trackId}")]
    [EndpointSummary("Lets a hidden track be recommended again.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> IncludeTrack(Guid trackId) =>
        await _exclusions.Remove(trackId) == ExclusionResult.Done
            ? Ok()
            : NotFound(new ApiError("This track isn’t excluded."));
}
