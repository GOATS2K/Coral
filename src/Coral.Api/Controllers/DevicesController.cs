using Coral.Dto;
using System.Security.Claims;
using Coral.Dto.Auth;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DevicesController : ControllerBase
{
    private readonly IDeviceService _deviceService;

    public DevicesController(IDeviceService deviceService)
    {
        _deviceService = deviceService;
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
            return Unauthorized(new ApiError("Invalid user claims"));
        }

        Guid? currentDeviceId = Guid.TryParse(deviceIdClaim, out var deviceId) ? deviceId : null;

        var devices = await _deviceService.GetUserDevicesAsync(userId, currentDeviceId);
        return Ok(devices);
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
            return Unauthorized(new ApiError("Invalid user claims"));
        }

        var success = await _deviceService.DeleteDeviceAsync(userId, id);
        if (!success)
        {
            return NotFound(new ApiError("Device not found."));
        }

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
            return Unauthorized(new ApiError("Invalid user claims"));
        }

        await _deviceService.DeleteOtherDevicesAsync(userId, deviceId);
        return NoContent();
    }
}
