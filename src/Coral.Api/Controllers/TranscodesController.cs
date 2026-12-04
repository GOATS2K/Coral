using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services.Delivery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// The server's transcodes: HLS streams and file conversions, by the ids the stream and download endpoints return.
/// Kept in memory until the server restarts.
/// </summary>
[Route("api/transcodes")]
[ApiController]
[Authorize]
[Produces("application/json")]
public class TranscodesController : ControllerBase
{
    private readonly ITrackDeliveryService _deliveryService;

    public TranscodesController(ITrackDeliveryService deliveryService)
    {
        _deliveryService = deliveryService;
    }

    [HttpGet("{transcodeId}")]
    [ProducesResponseType<TranscodeJobDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public ActionResult<TranscodeJobDto> GetTranscode(Guid transcodeId)
    {
        var job = _deliveryService.GetTranscode(transcodeId);
        return job != null ? job : NotFound(new ApiError("Transcode not found."));
    }
}
