using Coral.Encoders;
using Coral.Configuration;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Delivery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/stream")]
[ApiController]
[Authorize]
public class StreamController : ControllerBase
{
    private readonly ILibraryService _libraryService;
    private readonly ITrackDeliveryService _deliveryService;
    private readonly ITranscoderService _transcoderService;
    private readonly ISignedUrlService _signedUrlService;
    private readonly ILogger<StreamController> _logger;

    private const int MaxRetries = 10;
    private const int RetryDelayMs = 50;

    private string GetRequestScheme()
    {
        if (HttpContext.Request.Headers.TryGetValue("X-Forwarded-Proto", out var scheme) && scheme.Count > 0)
        {
            return scheme.ToString();
        }
        return HttpContext.Request.Scheme;
    }

    public StreamController(
        ILibraryService libraryService,
        ITrackDeliveryService deliveryService,
        ITranscoderService transcoderService,
        ISignedUrlService signedUrlService,
        ILogger<StreamController> logger)
    {
        _libraryService = libraryService;
        _deliveryService = deliveryService;
        _transcoderService = transcoderService;
        _signedUrlService = signedUrlService;
        _logger = logger;
    }

    /// <summary>
    /// Returns where to play a track. Lossy sources are never re-encoded.
    /// </summary>
    /// <param name="trackId">The track.</param>
    /// <param name="delivery">hls:fmp4 (default), hls:ts (MP3 and AAC only) or original (a single file).</param>
    /// <param name="codecs">Comma-separated codecs the client decodes (flac, alac, pcm, aac, mp3, opus, vorbis).
    /// Default: whatever the delivery carries.</param>
    /// <param name="quality">lossless (default; WAV/AIFF become FLAC), original (the stored audio) or aac:&lt;kbps&gt; (lossless sources only).</param>
    /// <param name="start">Where a converted HLS stream may begin, in seconds of the track, so a time far into it plays at
    /// once. The answer's start says where it does begin. A copied stream always has the whole track.</param>
    /// <response code="422">The client can't take this track with these options, e.g. a lossy source in a codec it doesn't decode.</response>
    [HttpGet]
    [Route("tracks/{trackId}")]
    [ProducesResponseType<StreamDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ApiError>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<StreamDto>> GetStream(
        Guid trackId,
        [FromQuery] string? delivery,
        [FromQuery] string? codecs,
        [FromQuery] string? quality,
        [FromQuery] int start = 0)
    {
        var parsed = DeliveryResolver.Parse(delivery, codecs, quality, isDownload: false);
        if (parsed.Options == null)
        {
            return BadRequest(new ApiError(parsed.Error!));
        }

        var planned = await PlanDelivery(trackId, parsed.Options);
        if (planned.ErrorResult != null)
        {
            return planned.ErrorResult;
        }

        try
        {
            return await _deliveryService.CreateStream(planned.Track!, planned.Plan!, parsed.Options, LinkContext(), start);
        }
        catch (EncoderUnavailableException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError(ex.Message));
        }
        catch (Exception ex) when (ex is ApplicationException or ArgumentException)
        {
            _logger.LogError(ex, "Couldn't start the stream for track {TrackId}", trackId);
            return StatusCode(StatusCodes.Status500InternalServerError, new ApiError("Couldn’t start this track. Check the server log."));
        }
    }

    /// <summary>
    /// Serves a track as a single file: the stored file, or a transcode of it.
    /// Takes the same options as the stream endpoint, with delivery=original.
    /// Needs a signed URL (from the stream or download endpoints) or a signed-in user.
    /// </summary>
    [HttpGet]
    [Route("tracks/{trackId}/file")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ApiError>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult> GetFile(
        Guid trackId,
        [FromQuery] string? codecs,
        [FromQuery] string? quality,
        [FromQuery] string? delivery,
        [FromQuery] long? expires,
        [FromQuery] string? signature)
    {
        var signed = expires != null
                     && !string.IsNullOrEmpty(signature)
                     && _signedUrlService.ValidateSignature(trackId, expires.Value, signature);
        if (!signed && User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized(new ApiError("This link has expired. Sign in, or get a new link."));
        }

        var parsed = DeliveryResolver.Parse(delivery, codecs, quality, isDownload: true);
        if (parsed.Options == null)
        {
            return BadRequest(new ApiError(parsed.Error!));
        }
        if (parsed.Options.Delivery != DeliveryMode.Original)
        {
            return BadRequest(new ApiError("Files use delivery=original. Get HLS streams from /api/stream/tracks/{trackId}."));
        }

        var planned = await PlanDelivery(trackId, parsed.Options);
        if (planned.ErrorResult != null)
        {
            return planned.ErrorResult;
        }

        DeliveredFile file;
        try
        {
            file = await _deliveryService.GetFile(planned.Track!, planned.Plan!);
        }
        catch (EncoderUnavailableException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError(ex.Message));
        }
        catch (Exception ex) when (ex is ApplicationException or ArgumentException)
        {
            _logger.LogError(ex, "Couldn't make the file for track {TrackId}", trackId);
            return StatusCode(StatusCodes.Status500InternalServerError, new ApiError("Couldn’t prepare this track. Check the server log."));
        }

        var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return File(stream, file.ContentType, enableRangeProcessing: true);
    }

    /// <summary>HEAD for the file endpoint. Left out of the OpenAPI document so GET keeps the only operation id.</summary>
    [HttpHead]
    [Route("tracks/{trackId}/file")]
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<ActionResult> HeadFile(
        Guid trackId,
        [FromQuery] string? codecs,
        [FromQuery] string? quality,
        [FromQuery] string? delivery,
        [FromQuery] long? expires,
        [FromQuery] string? signature) =>
        GetFile(trackId, codecs, quality, delivery, expires, signature);

    /// <param name="Track">The track, when found.</param>
    /// <param name="Plan">What the client gets, when the request can be met.</param>
    /// <param name="ErrorResult">The error response otherwise.</param>
    private record PlannedDelivery(Track? Track, DeliveryPlan? Plan, ActionResult? ErrorResult);

    private async Task<PlannedDelivery> PlanDelivery(Guid trackId, DeliveryOptions options)
    {
        var track = await _libraryService.GetTrack(trackId);
        if (track == null)
        {
            return new PlannedDelivery(null, null, NotFound(new ApiError("Track not found.")));
        }

        var sourceCodec = await _deliveryService.GetSourceCodec(track);
        if (sourceCodec == null)
        {
            _logger.LogError("Couldn't read the audio stream of {FilePath}", track.AudioFile.FilePath);
            return new PlannedDelivery(track, null,
                StatusCode(StatusCodes.Status500InternalServerError, new ApiError("The server can't read this track's audio.")));
        }

        var resolution = DeliveryResolver.Resolve(sourceCodec, options);
        if (resolution.Plan == null)
        {
            return new PlannedDelivery(track, null, UnprocessableEntity(new ApiError(resolution.Error!)));
        }

        return new PlannedDelivery(track, resolution.Plan, null);
    }

    private DeliveryLinkContext LinkContext() =>
        new($"{GetRequestScheme()}://{HttpContext.Request.Host}",
            (trackId, url) => _signedUrlService.GenerateSignedUrl(trackId, url));

    private static readonly HashSet<string> AllowedHlsExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u8",
        ".m4s",
        ".mp4",
        ".ts"
    };

    /// <summary>
    /// Serves HLS files (manifests and segments) with retry logic for files being written.
    /// </summary>
    [HttpGet]
    [Route("hls/{jobId}/{fileName}")]
    [AllowAnonymous]
    public async Task<ActionResult> ServeHlsFile(Guid jobId, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        // A name alone, never a path: on Windows a backslash or a drive in it leads out of the job's folder
        if (!AllowedHlsExtensions.Contains(extension) || Path.GetFileName(fileName) != fileName)
        {
            return BadRequest(new ApiError("Not an HLS file."));
        }

        var fullPath = Path.Combine(ApplicationConfiguration.HLSDirectory, jobId.ToString(), fileName);
        // keeps the encode alive: abandoned streams are stopped
        _transcoderService.MarkAccessed(jobId);

        var contentType = extension.ToLowerInvariant() switch
        {
            ".m3u8" => "application/vnd.apple.mpegurl",
            ".m4s" or ".mp4" => "audio/mp4",
            ".ts" => "video/mp2t",
            _ => "application/octet-stream"
        };

        var attempt = 0;
        while (true)
        {
            try
            {
                var stream = new FileStream(
                    fullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite);

                Response.Headers.Append("Cache-Control", "no-cache, no-store");
                return File(stream, contentType, enableRangeProcessing: true);
            }
            catch (FileNotFoundException)
            {
                return NotFound(new ApiError("HLS file not found."));
            }
            catch (IOException ex) when (attempt < MaxRetries)
            {
                attempt++;
                _logger.LogDebug(
                    "IOException reading HLS file {FilePath}, attempt {Attempt}/{MaxRetries}: {Message}",
                    fullPath,
                    attempt,
                    MaxRetries,
                    ex.Message);

                await Task.Delay(RetryDelayMs);
            }
        }
    }

    /// <summary>HEAD for HLS files. Left out of the OpenAPI document so GET keeps the only operation id.</summary>
    [HttpHead]
    [Route("hls/{jobId}/{fileName}")]
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<ActionResult> HeadHlsFile(Guid jobId, string fileName) => ServeHlsFile(jobId, fileName);
}
