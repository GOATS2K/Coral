using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/tracks")]
[ApiController]
[Authorize]
public class TracksController : ControllerBase
{
    private readonly ILibraryService _libraryService;

    public TracksController(ILibraryService libraryService)
    {
        _libraryService = libraryService;
    }

    [HttpGet]
    public async IAsyncEnumerable<TrackDto> Tracks()
    {
        await foreach (var track in _libraryService.GetTracks())
        {
            yield return track;
        }
    }

    [HttpGet]
    [Route("{trackId}/recommendations")]
    [ProducesResponseType<List<SimpleTrackDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<SimpleTrackDto>>> RecommendationsForTrack(Guid trackId)
    {
        var tracks = await _libraryService.GetRecommendationsForTrack(trackId);
        if (tracks.Count == 0)
            return NotFound(new ApiError("No recommendations for this track."));
        return Ok(tracks);
    }

    [HttpGet]
    [Route("{trackId}/radio")]
    [EndpointSummary("Track radio: the track, then up to 50 similar tracks, never two from the same album in a row. Not saved.")]
    [ProducesResponseType<List<SimpleTrackDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<SimpleTrackDto>>> RadioForTrack(Guid trackId)
    {
        var tracks = await _libraryService.GetRadioForTrack(trackId);
        if (tracks.Count == 0)
            return NotFound(new ApiError("No recommendations for this track."));
        return Ok(tracks);
    }
}
