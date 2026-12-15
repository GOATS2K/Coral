using Coral.Dto;
using System.Security.Claims;
using Coral.Dto.Auth;
using Coral.Services;
using Coral.Api.RemoteControl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DevicesController : ControllerBase
{
    private readonly IDeviceService _deviceService;
    private readonly PlaybackCoordinator _playback;

    public DevicesController(IDeviceService deviceService, PlaybackCoordinator playback)
    {
        _deviceService = deviceService;
        _playback = playback;
    }

    [HttpGet]
    [EndpointSummary("The current user's devices (sessions), most recently seen first. isCurrent marks this one.")]
    [ProducesResponseType<List<DeviceDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<List<DeviceDto>>> GetDevices()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var deviceIdClaim = User.FindFirst("device_id")?.Value;

        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        Guid? currentDeviceId = Guid.TryParse(deviceIdClaim, out var deviceId) ? deviceId : null;

        var devices = await _deviceService.GetUserDevicesAsync(userId, currentDeviceId);
        return Ok(devices);
    }

    [HttpPatch("{id}")]
    [EndpointSummary("Renames one of the current user's devices.")]
    [EndpointDescription("The name shows in Sessions and in Play on. Sign-ins no longer overwrite it. An empty or null "
        + "name goes back to the name the device signs in with.")]
    [ProducesResponseType<DeviceDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DeviceDto>> RenameDevice(Guid id, [FromBody] RenameDeviceRequest request)
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }
        if (request.Name?.Trim().Length > 100)
        {
            return BadRequest(new ApiError("Device names can be at most 100 characters."));
        }

        if (!await _deviceService.RenameDeviceAsync(userId, id, request.Name))
        {
            return NotFound(new ApiError("Device not found."));
        }

        await _playback.DevicesChanged(userId);
        var current = Guid.TryParse(User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value, out var deviceId) ? deviceId : (Guid?)null;
        var devices = await _deviceService.GetUserDevicesAsync(userId, current);
        return Ok(devices.Single(d => d.Id == id));
    }

    [HttpDelete("{id}")]
    [EndpointSummary("Signs a device out and removes it.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteDevice(Guid id)
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        var success = await _deviceService.DeleteDeviceAsync(userId, id);
        if (!success)
        {
            return NotFound(new ApiError("Device not found."));
        }

        await _playback.DevicesChanged(userId);
        return NoContent();
    }

    [HttpPost("sign-out-others")]
    [EndpointSummary("Signs out and removes every device of the current user except this one.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SignOutOtherDevices()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var deviceIdClaim = User.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId) || !Guid.TryParse(deviceIdClaim, out var deviceId))
        {
            return Unauthorized(new ApiError("Your sign-in isn’t valid. Sign in again."));
        }

        await _deviceService.DeleteOtherDevicesAsync(userId, deviceId);
        await _playback.DevicesChanged(userId);
        return NoContent();
    }
}
