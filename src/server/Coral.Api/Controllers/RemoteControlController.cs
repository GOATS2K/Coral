using System.Security.Claims;
using Coral.Api.RemoteControl;
using Coral.Dto;
using Coral.Dto.RemoteControl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>Remote control ("Play on"). Live updates and commands go through the SignalR hub at /hubs/playback.</summary>
[ApiController]
[Route("api/remote")]
[Authorize]
public class RemoteControlController : ControllerBase
{
    private readonly PlaybackCoordinator _coordinator;

    public RemoteControlController(PlaybackCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    [HttpGet("snapshot")]
    [EndpointSummary("The user's devices, playback state and queue, as the hub's Register returns them.")]
    [EndpointDescription("For showing Play on without a hub connection. Devices that aren't connected to the hub "
        + "show as offline. Changes after this arrive over /hubs/playback.")]
    [ProducesResponseType<PlaybackSnapshotDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PlaybackSnapshotDto>> Snapshot()
    {
        if (!Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

        var known = await _coordinator.KnownDevices(userId);
        await _coordinator.Run((now, sessions) => sessions.UpdateKnownDevices(userId, known, now));
        var snapshot = await _coordinator.Run((now, sessions) => sessions.Snapshot(userId, now), _ => []);
        return Ok(snapshot ?? EmptySnapshot(known));
    }

    [HttpGet("hub-types")]
    [EndpointSummary("Lists the hub's message types for generated clients. Not for calling.")]
    [EndpointDescription("Its only purpose is to put the /hubs/playback payload schemas into openapi.json. It answers 404.")]
    [ProducesResponseType<PlaybackHubTypesDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public ActionResult<PlaybackHubTypesDto> HubTypes() => NotFound(new ApiError("Not for calling: see the schema."));

    private static PlaybackSnapshotDto EmptySnapshot(List<Coral.Services.RemoteControl.KnownPlaybackDevice> known)
    {
        var now = DateTimeOffset.UtcNow;
        return new PlaybackSnapshotDto(
            known.Select(d => new PlaybackDeviceDto(d.Id, d.Name, d.Kind, false, false, true, false, d.LastActiveAt)).ToList(),
            new PlaybackStateDto(0, null, 0, null, null, false, 0, now, now, false, null, RepeatMode.Off, false, null, null),
            new PlaybackQueueDto(0, []));
    }
}
