using System.Security.Claims;
using Coral.Api.RemoteControl;
using Coral.Dto.Auth;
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

    [HttpPost("leave")]
    [EndpointSummary("A page that goes away (it closed, or went into the back/forward cache) gives up its hub connection.")]
    [EndpointDescription("Made for navigator.sendBeacon on pagehide. If it was the device's last connection and the "
        + "active player, playback ends at once, without the grace for lost connections. If the same device registers "
        + "again within the grace (a reload), it is the player again, paused. Unknown connections are ignored.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Leave(LeaveRequestDto request)
    {
        if (!Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)
            || !Guid.TryParse(User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value, out var deviceId))
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));

        await _coordinator.Run((now, sessions) => sessions.Leave(userId, deviceId, request.ConnectionId, now));
        return NoContent();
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
