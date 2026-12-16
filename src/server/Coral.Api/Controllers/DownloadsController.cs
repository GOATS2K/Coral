using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Delivery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// Offline sync. Creating a sync job plans every track of a track, album, artist or playlist with one set of
/// options (codecs and quality, as on the stream endpoint; delivery is always original) and starts the
/// transcodes they need. Each track carries what a client needs to download it and to show, search and
/// play it offline, plus the id of its transcode. A track's link works at once: when its transcode is still
/// running, the download waits for it.
/// </summary>
[Route("api/downloads")]
[ApiController]
[Authorize]
[Produces("application/json")]
public class DownloadsController : ControllerBase
{
    private readonly ITrackDeliveryService _deliveryService;
    private readonly ISignedUrlService _signedUrlService;

    public DownloadsController(ITrackDeliveryService deliveryService, ISignedUrlService signedUrlService)
    {
        _deliveryService = deliveryService;
        _signedUrlService = signedUrlService;
    }

    [HttpPost("tracks/{trackId}")]
    [ProducesResponseType<SyncJobDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SyncJobDto>> SyncTrack(Guid trackId, [FromQuery] string? codecs, [FromQuery] string? quality) =>
        CreateSyncJob(SyncJobScope.Track, trackId, codecs, quality);

    [HttpPost("albums/{albumId}")]
    [ProducesResponseType<SyncJobDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SyncJobDto>> SyncAlbum(Guid albumId, [FromQuery] string? codecs, [FromQuery] string? quality) =>
        CreateSyncJob(SyncJobScope.Album, albumId, codecs, quality);

    /// <summary>The tracks where the artist is a main artist.</summary>
    [HttpPost("artists/{artistId}")]
    [ProducesResponseType<SyncJobDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SyncJobDto>> SyncArtist(Guid artistId, [FromQuery] string? codecs, [FromQuery] string? quality) =>
        CreateSyncJob(SyncJobScope.Artist, artistId, codecs, quality);

    /// <summary>The playlist's tracks in playlist order; a track listed twice appears once.</summary>
    [HttpPost("playlists/{playlistId}")]
    [ProducesResponseType<SyncJobDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<SyncJobDto>> SyncPlaylist(Guid playlistId, [FromQuery] string? codecs, [FromQuery] string? quality) =>
        CreateSyncJob(SyncJobScope.Playlist, playlistId, codecs, quality);

    /// <summary>
    /// A sync job's current state: each track's status, transcode and file size.
    /// Jobs are kept in memory for 7 days; after a server restart, create the job again.
    /// </summary>
    [HttpGet("jobs/{syncJobId}")]
    [ProducesResponseType<SyncJobDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public ActionResult<SyncJobDto> GetSyncJob(Guid syncJobId)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized(new ApiError("Not signed in."));
        }

        var job = _deliveryService.GetSyncJob(userId, syncJobId, LinkContext());
        return job != null ? job : NotFound(new ApiError("Download not found."));
    }

    /// <summary>Deletes a sync job and cancels the transcodes only it was waiting for.</summary>
    [HttpDelete("jobs/{syncJobId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> CancelSyncJob(Guid syncJobId)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized(new ApiError("Not signed in."));
        }

        return await _deliveryService.CancelSyncJob(userId, syncJobId)
            ? NoContent()
            : NotFound(new ApiError("Download not found."));
    }

    private async Task<ActionResult<SyncJobDto>> CreateSyncJob(SyncJobScope scope, Guid id, string? codecs, string? quality)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized(new ApiError("Not signed in."));
        }

        var parsed = DeliveryResolver.Parse("original", codecs, quality, isDownload: true);
        if (parsed.Options == null)
        {
            return BadRequest(new ApiError(parsed.Error!));
        }

        var job = await _deliveryService.CreateSyncJob(userId, scope, id, parsed.Options, LinkContext());
        if (job == null)
        {
            return NotFound(new ApiError($"{scope} not found."));
        }

        return CreatedAtAction(nameof(GetSyncJob), new { syncJobId = job.Id }, job);
    }

    private DeliveryLinkContext LinkContext()
    {
        var scheme = Request.Headers.TryGetValue("X-Forwarded-Proto", out var forwarded) && forwarded.Count > 0
            ? forwarded.ToString()
            : Request.Scheme;
        return new DeliveryLinkContext(
            $"{scheme}://{Request.Host}",
            (trackId, url) => _signedUrlService.GenerateSignedUrl(trackId, url));
    }

    private bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out userId);
}
