using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// The signed-in user's playlists. Another user's playlist answers 404, as if it didn't exist.
/// Positions are 0-based and contiguous. A track can be in a playlist more than once: entries are addressed by
/// their own id (playlistTrackId), not the track id. Every change moves the playlist to the top of the list.
/// </summary>
[Route("api/playlists")]
[ApiController]
[Authorize]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
public class PlaylistsController : ControllerBase
{
    private readonly IUserPlaylistService _playlists;

    public PlaylistsController(IUserPlaylistService playlists)
    {
        _playlists = playlists;
    }

    [HttpGet]
    [EndpointSummary("The user's playlists, most recently changed first.")]
    [ProducesResponseType<List<PlaylistSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<PlaylistSummaryDto>>> GetPlaylists()
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        return Ok(await _playlists.GetPlaylists(userId));
    }

    [HttpPost]
    [EndpointSummary("Creates a playlist, optionally with tracks in the order given.")]
    [ProducesResponseType<PlaylistDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PlaylistDto>> CreatePlaylist([FromBody] CreatePlaylistRequest request)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        var result = await _playlists.CreatePlaylist(userId, request);
        return result.Outcome == PlaylistOutcome.Done
            ? StatusCode(StatusCodes.Status201Created, result.Playlist)
            : Failure(result.Outcome);
    }

    [HttpGet("{playlistId}")]
    [EndpointSummary("A playlist with its tracks, in position order.")]
    [ProducesResponseType<PlaylistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlaylistDto>> GetPlaylist(Guid playlistId)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        var playlist = await _playlists.GetPlaylist(userId, playlistId);
        return playlist != null ? Ok(playlist) : Failure(PlaylistOutcome.NotFound);
    }

    [HttpPatch("{playlistId}")]
    [EndpointSummary("Renames a playlist or changes its description. Fields left out are kept.")]
    [ProducesResponseType<PlaylistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlaylistDto>> UpdatePlaylist(Guid playlistId, [FromBody] UpdatePlaylistRequest request)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        return Respond(await _playlists.UpdatePlaylist(userId, playlistId, request));
    }

    [HttpDelete("{playlistId}")]
    [EndpointSummary("Deletes a playlist.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeletePlaylist(Guid playlistId)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        return await _playlists.DeletePlaylist(userId, playlistId) ? NoContent() : Failure(PlaylistOutcome.NotFound);
    }

    [HttpPost("{playlistId}/tracks")]
    [EndpointSummary("Adds tracks, in the order given, at position (0-based); without a position they go at the end.")]
    [ProducesResponseType<PlaylistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlaylistDto>> AddPlaylistTracks(Guid playlistId, [FromBody] AddPlaylistTracksRequest request)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        return Respond(await _playlists.AddTracks(userId, playlistId, request));
    }

    [HttpDelete("{playlistId}/tracks/{playlistTrackId}")]
    [EndpointSummary("Removes one entry from a playlist. The entries after it move up.")]
    [ProducesResponseType<PlaylistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlaylistDto>> RemovePlaylistTrack(Guid playlistId, Guid playlistTrackId)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        return Respond(await _playlists.RemoveTrack(userId, playlistId, playlistTrackId));
    }

    [HttpPut("{playlistId}/tracks/{playlistTrackId}/position")]
    [EndpointSummary("Moves an entry to another position (0-based, less than the track count).")]
    [ProducesResponseType<PlaylistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PlaylistDto>> SetPlaylistTrackPosition(
        Guid playlistId, Guid playlistTrackId, [FromBody] SetPlaylistTrackPositionRequest request)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        return Respond(await _playlists.MoveTrack(userId, playlistId, playlistTrackId, request.Position));
    }

    [HttpGet("{playlistId}/recommendations")]
    [EndpointSummary("Tracks like the playlist's that aren't in it. Each call draws a new set. Send the same seed for the same set.")]
    [ProducesResponseType<List<SimpleTrackDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<SimpleTrackDto>>> RecommendationsForPlaylist(Guid playlistId,
        [FromQuery] int? seed = null, [FromQuery, Range(1, 1000)] int limit = PlaylistRecommender.DefaultLimit)
    {
        if (!TryGetUserId(out var userId)) return InvalidClaims();
        var tracks = await _playlists.GetRecommendations(userId, playlistId, seed, limit);
        return tracks != null ? Ok(tracks) : Failure(PlaylistOutcome.NotFound);
    }

    private ActionResult Respond(PlaylistResult result) =>
        result.Outcome == PlaylistOutcome.Done ? Ok(result.Playlist) : Failure(result.Outcome);

    private ActionResult Failure(PlaylistOutcome outcome) => outcome switch
    {
        PlaylistOutcome.NotFound => NotFound(new ApiError("Playlist or track not found.")),
        PlaylistOutcome.UnknownTracks => BadRequest(new ApiError("Some of those tracks aren't in the library.")),
        PlaylistOutcome.BadPosition => BadRequest(new ApiError("That position is outside the playlist.")),
        PlaylistOutcome.BadName => BadRequest(new ApiError("A playlist needs a name.")),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };

    private ActionResult InvalidClaims() => Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

    private bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out userId);
}
