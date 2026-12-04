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
    public async Task<ActionResult<List<SimpleTrackDto>>> RecommendationsForTrack(Guid trackId)
    {
        var tracks = await _libraryService.GetRecommendationsForTrack(trackId);
        if (tracks.Count == 0)
            return NotFound();
        return Ok(tracks);
    }
}
