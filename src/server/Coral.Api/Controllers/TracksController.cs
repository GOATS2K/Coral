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
    private readonly IAnalysisRequests _analysisRequests;
    private readonly ITrackGroupService _trackGroups;

    public TracksController(ILibraryService libraryService, IAnalysisRequests analysisRequests, ITrackGroupService trackGroups)
    {
        _libraryService = libraryService;
        _analysisRequests = analysisRequests;
        _trackGroups = trackGroups;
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
    [Route("page")]
    [EndpointSummary("One page of the Tracks list, sorted and found on the server, with the total for this Find.")]
    [ProducesResponseType<TrackPageDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TrackPageDto>> TrackPage(TrackSort sort = TrackSort.Title, string? find = null,
        int offset = 0, int limit = 200)
    {
        return Ok(await _libraryService.GetTrackPage(sort, find, Math.Max(offset, 0), Math.Clamp(limit, 1, 600)));
    }

    /// <summary>The most ids one call gives: a pick of the whole library.</summary>
    public const int MaxIds = 100_000;

    [HttpGet]
    [Route("ids")]
    [EndpointSummary("The ids of a range of the Tracks list, in the same sort and Find as its pages: a Shift range " +
        "over rows that have not loaded. Ids only. Every signed-in user.")]
    [ProducesResponseType<List<Guid>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<Guid>>> TrackIds(TrackSort sort = TrackSort.Title, string? find = null,
        int offset = 0, int count = 500)
    {
        return Ok(await _libraryService.GetTrackIds(sort, find, Math.Max(offset, 0), Math.Clamp(count, 1, MaxIds)));
    }

    [HttpGet]
    [Route("shuffle")]
    [EndpointSummary("Up to limit tracks in random order: the library, or exactly the Tracks list's matches for find. " +
        "With no find, tracks over 20 minutes and hidden tracks are left out.")]
    [ProducesResponseType<List<SimpleTrackDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<SimpleTrackDto>>> Shuffle(string? find = null, int limit = 500)
    {
        return Ok(await _libraryService.GetShuffle(find, Math.Clamp(limit, 1, 500)));
    }

    [HttpGet]
    [Route("group")]
    [EndpointSummary("Up to limit tracks of one label, genre or year, or of the compilations, to play. In order: the " +
        "releases newest or oldest first (albums without a year last), each in disc and track order. With shuffle: in " +
        "random order, without tracks over 20 minutes and hidden tracks, unless that leaves none. A label or genre is " +
        "found by the id of any of its spellings. A year after next year has no tracks.")]
    [ProducesResponseType<List<SimpleTrackDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<SimpleTrackDto>>> GroupTracks(Guid? labelId = null, Guid? genreId = null,
        int? year = null, bool compilations = false, ReleaseOrder order = ReleaseOrder.Newest, bool shuffle = false,
        int limit = 500)
    {
        var group = new TrackGroup(labelId, genreId, year, compilations);
        if (!group.IsOne)
            return BadRequest(new ApiError("Choose one label, genre, year or the compilations."));
        var answer = await _trackGroups.GetTracks(group, order, shuffle, Math.Clamp(limit, 1, 500));
        return answer.Outcome switch
        {
            TrackGroupOutcome.LabelNotFound => NotFound(new ApiError("Label not found.")),
            TrackGroupOutcome.GenreNotFound => NotFound(new ApiError("Genre not found.")),
            _ => Ok(answer.Tracks),
        };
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

    [HttpGet]
    [Route("{trackId}/file")]
    [AdminOnly]
    [EndpointSummary("The path of the track's audio file on the server's disk, for Show in Explorer on the same computer.")]
    [ProducesResponseType<TrackFileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TrackFileDto>> TrackFile(Guid trackId)
    {
        if (await _libraryService.GetTrack(trackId) is not { AudioFile.FilePath: { Length: > 0 } path })
            return NotFound(new ApiError("This track isn’t in the library."));
        return Ok(new TrackFileDto { Path = path });
    }

    [HttpPost]
    [Route("{trackId}/analyse")]
    [AdminOnly]
    [EndpointSummary("Analyses the track again: its key, BPM, mood and embedding. A key or BPM from a tag stays.")]
    [ProducesResponseType<AnalysisQueuedDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AnalysisQueuedDto>> AnalyseTrack(Guid trackId)
    {
        var queued = await _analysisRequests.AnalyseTrack(trackId, HttpContext.RequestAborted);
        return queued switch
        {
            null => NotFound(new ApiError("This track isn’t in the library.")),
            0 => BadRequest(new ApiError("Only tracks from 1 to 15 minutes are analysed.")),
            _ => Accepted(new AnalysisQueuedDto { Tracks = queued.Value }),
        };
    }
}
