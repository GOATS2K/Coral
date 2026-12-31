using Coral.Api.Attributes;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Encoders;
using Coral.Services;
using Coral.Services.Helpers;
using Coral.Services.Sharing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// What anyone with a link gets, without an account: one album. <see cref="SharedLinkFilter"/> checks the link of every
/// request. Who is signed in never matters here, and an answer has no id of Coral's (see <see cref="SharedKeys"/>).
/// </summary>
[Route("api/shared/{token}")]
[ApiController]
[AllowAnonymous]
[SkipSessionValidation]
[ServiceFilter<SharedLinkFilter>]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
public class SharedAlbumController(
    SharedAlbumService albums,
    SharedAudio audio,
    ITranscoderService transcoder,
    ILogger<SharedAlbumController> logger) : ControllerBase
{
    private SharedLink Link => HttpContext.Features.Get<SharedLink>()!;

    [HttpGet]
    [EndpointSummary("The shared album. 404 when the link is wrong, disabled or over.")]
    [ProducesResponseType<SharedAlbumDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SharedAlbumDto>> SharedAlbum(string token) =>
        await albums.Album(Link) is { } album ? album : Gone();

    [HttpGet("cover")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> SharedCover(string token, [FromQuery] ArtworkSize size = ArtworkSize.Medium)
    {
        if (await albums.CoverPath(Link, size) is not { } path || !System.IO.File.Exists(path))
            return NotFound(new ApiError("Artwork not found."));
        // The browser asks each time, so a disabled link has no cover either
        Response.Headers.CacheControl = "private, no-cache";
        return PhysicalFile(path, MimeTypeHelper.GetMimeTypeForExtension(Path.GetExtension(path)));
    }

    [HttpGet("tracks/{key:guid}/stream")]
    [EndpointSummary("Where to play a track of the album. HLS only. Delivery, codecs and quality (as in GET /api/stream/tracks/{trackId}) count only when the link has downloads.")]
    [ProducesResponseType<SharedStreamDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ApiError>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SharedStreamDto>> SharedStream(string token, Guid key, [FromQuery] string? delivery,
        [FromQuery] string? codecs, [FromQuery] string? quality, [FromQuery] int start = 0)
    {
        try
        {
            var result = await audio.Stream(Link, key, new SharedStreamWish(delivery, codecs, quality), start);
            return result switch
            {
                { Stream: { } stream } => stream,
                { Error: { } error } => UnprocessableEntity(new ApiError(error)),
                _ => Gone(),
            };
        }
        catch (EncoderUnavailableException e)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError(e.Message));
        }
        catch (Exception e) when (e is ApplicationException or ArgumentException)
        {
            logger.LogError(e, "Couldn't start the stream of a shared track");
            return StatusCode(StatusCodes.Status500InternalServerError, new ApiError("Couldn’t start this track. Check the server log."));
        }
    }

    [HttpGet("hls/{stream:guid}/{fileName}")]
    [EndpointSummary("The playlist and the audio of a stream this link gave out.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> SharedHlsFile(string token, Guid stream, string fileName)
    {
        if (audio.JobOf(Link, stream) is not { } jobId)
            return NotFound(new ApiError("HLS file not found."));
        transcoder.MarkAccessed(jobId);
        return await HlsFiles.Open(jobId, fileName, Response, logger);
    }

    [HttpGet("tracks/{key:guid}/file")]
    [SharedDownload]
    [EndpointSummary("Downloads a track's stored file, when the link has downloads.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> DownloadSharedTrack(string token, Guid key) =>
        await audio.File(Link, key) is { } file
            ? PhysicalFile(file.Path, MimeTypeHelper.GetMimeTypeForExtension(Path.GetExtension(file.Name)), file.Name, enableRangeProcessing: true)
            : NoDownload();

    [HttpGet("file")]
    [SharedDownload]
    [EndpointSummary("Downloads the album as a zip of its stored files, when the link has downloads.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> DownloadSharedAlbum(string token) =>
        await audio.Files(Link) is { Count: > 0 } files && await albums.Album(Link) is { } album
            ? new ZipResult(files, SharedAudio.SafeName(album.Name))
            : NoDownload();

    private NotFoundObjectResult Gone() => NotFound(new ApiError(SharedLinkFilter.Gone));

    private NotFoundObjectResult NoDownload() => Link.Downloads ? Gone() : NotFound(new ApiError("This link has no downloads."));

    /// <summary>Writes the zip while it is sent. An error halfway ends the connection, so the browser says that it failed.</summary>
    private sealed class ZipResult(IReadOnlyList<SharedFile> files, string name) : ActionResult
    {
        public override async Task ExecuteResultAsync(ActionContext context)
        {
            var http = context.HttpContext;
            http.Response.ContentType = "application/zip";
            var header = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("attachment");
            header.SetHttpFileName($"{name}.zip");
            http.Response.Headers.ContentDisposition = header.ToString();
            await SharedAudio.WriteZip(files, http.Response.Body, http.RequestAborted);
        }
    }
}
