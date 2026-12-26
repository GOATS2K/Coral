using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Auth;
using Coral.Dto.History;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/history")]
[ApiController]
[Authorize]
public class HistoryController : ControllerBase
{
    private readonly IHistoryService _historyService;

    public HistoryController(IHistoryService historyService)
    {
        _historyService = historyService;
    }

    [HttpPost]
    [Route("plays")]
    [EndpointSummary("Log that the current user played a track.")]
    [EndpointDescription(
        "Call once when a track starts playing. Stores the play in the user's history and, when playedAt is "
        + "omitted or within the last 5 minutes, shows it as now playing at Last.fm. "
        + "Plays with a listened time are sent to Last.fm once they count, also when logged later (e.g. after being offline). "
        + "Send an id (a GUID the app makes) to report the listened time with PUT api/history/plays/{id}; "
        + "such a play starts at 0 listened seconds. The same id again changes nothing (204). "
        + "409 if another user's play has the id. "
        + "Send seedTrackId or seedPlaylistId for a play started from a recommendation (400 for both): with a "
        + "listened time, such plays change the user's track recommendations.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> LogPlay([FromBody] LogPlayRequest request)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

        var playedAt = request.PlayedAt?.UtcDateTime;
        if (playedAt > DateTime.UtcNow + HistoryService.LivePlayWindow)
            return BadRequest(new ApiError("The play time is in the future."));

        var result = await _historyService.LogPlay(
            userId, GetDeviceId(), request.TrackId, playedAt, request.PlaylistId, request.Id,
            new PlaySeed(request.SeedTrackId, request.SeedPlaylistId));
        return result switch
        {
            LogPlayResult.TrackNotFound => NotFound(new ApiError("Track not found.")),
            LogPlayResult.IdInUse => Conflict(new ApiError("This play id is in use.")),
            LogPlayResult.TwoSeeds => BadRequest(new ApiError("Send one seed only.")),
            _ => NoContent(),
        };
    }

    [HttpPut]
    [Route("plays/{id}")]
    [EndpointSummary("Report how long the current user has listened in a play.")]
    [EndpointDescription(
        "For a play logged with an id. listenedSeconds is the total so far: audio really played, without pauses "
        + "and seeks. The stored value never goes down, so a lower or repeated value changes nothing (204). "
        + "A value above the track's length is kept. The play counts in most played and recommendations once it "
        + "reaches half the track or 4 minutes. 404 if the user has no play with this id.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UpdatePlay(Guid id, [FromBody] UpdatePlayRequest request)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        if (request.ListenedSeconds < 0)
            return BadRequest(new ApiError("listenedSeconds must be 0 or more."));

        var result = await _historyService.UpdateListened(userId, id, request.ListenedSeconds);
        if (result == ListenedUpdate.NotFound)
            return NotFound(new ApiError("Play not found."));

        return NoContent();
    }

    [HttpGet]
    [Route("recent")]
    [EndpointSummary("What the current user played recently: albums and playlists, newest first.")]
    [EndpointDescription(
        "One entry per playlist the user played from (plays logged with a playlistId) and one per album for every "
        + "other play, each dated by its newest play. limit is 1-100.")]
    [ProducesResponseType<List<RecentlyPlayedDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<List<RecentlyPlayedDto>>> RecentlyPlayed([FromQuery] int limit = 50)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        if (limit is < 1 or > 100)
            return BadRequest(new ApiError("limit must be between 1 and 100"));

        return Ok(await _historyService.GetRecentlyPlayed(userId, limit));
    }

    [HttpGet]
    [Route("albums/most-played")]
    [EndpointSummary("The albums the current user played most.")]
    [EndpointDescription(
        "Ranked by the user's plays of each album's tracks, summed, counting only plays the user listened to for "
        + "half the track or 4 minutes (plays without a listened time count); ties broken by the most recent play. "
        + "Empty when the user has no history. limit is 1-100.")]
    [ProducesResponseType<List<SimpleAlbumDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<List<SimpleAlbumDto>>> MostPlayedAlbums([FromQuery] int limit = 20)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        if (limit is < 1 or > 100)
            return BadRequest(new ApiError("limit must be between 1 and 100"));

        return Ok(await _historyService.GetMostPlayedAlbums(userId, limit));
    }

    [HttpGet]
    [Route("recommendations/albums")]
    [EndpointSummary("Albums for the current user, based on their playback history.")]
    [EndpointDescription(
        "Uses only plays the user listened to for half the track or 4 minutes (plays without a listened time count). "
        + "Albums the user has never played, ranked by how similar they sound to the albums the user played most "
        + "and most recently. Each played album's weight is the sum of its plays, each halving in weight every 14 days; "
        + "the top albums with embeddings are used as seeds, and a candidate scores the seed weight times its similarity "
        + "summed over the seeds it is similar to. similarityPercentage is the candidate's closest match to any one seed. "
        + "Returns an empty list when the user has no history or none of the played albums have embeddings yet "
        + "(clients can fall back to e.g. recently added albums).")]
    [ProducesResponseType<List<AlbumRecommendationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<List<AlbumRecommendationDto>>> AlbumRecommendations([FromQuery] int limit = 20)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

        return Ok(await _historyService.GetAlbumRecommendations(userId, limit));
    }

    [HttpGet]
    [Route("artists/{artistId}/tracks")]
    [EndpointSummary("The current user's most played tracks by an artist.")]
    [EndpointDescription(
        "Tracks the artist appears on in any role (main, guest or remixer) that the current user has played, "
        + "ranked by play count (only plays the user listened to for half the track or 4 minutes; plays without a "
        + "listened time count), ties broken by the most recent play. availableRecords is how many more follow "
        + "this page. Empty when the user hasn't played the artist; 404 if the artist doesn't exist.")]
    [ProducesResponseType<PaginatedQuery<PlayedTrackDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaginatedQuery<PlayedTrackDto>>> MostPlayedArtistTracks(
        Guid artistId,
        [FromQuery] int limit = 5,
        [FromQuery] int offset = 0)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

        var result = await _historyService.GetMostPlayedTracksByArtist(userId, artistId, offset, limit);
        if (result == null)
            return NotFound(new ApiError("Artist not found."));

        return Ok(result);
    }

    private bool TryGetUserId(out Guid userId)
    {
        return Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out userId);
    }

    private Guid? GetDeviceId()
    {
        return Guid.TryParse(User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value, out var deviceId)
            ? deviceId
            : null;
    }
}
