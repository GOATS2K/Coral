using Coral.Api.Attributes;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Encoders;
using Coral.Services;
using Coral.Services.Delivery;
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
    ITrackDeliveryService deliveries,
    ITranscoderService transcoder,
    SharedStreams streams,
    ILogger<SharedAlbumController> logger) : ControllerBase
{
    /// <summary>The web app's streaming qualities.</summary>
    private static readonly int?[] Bitrates = [null, 128, 192, 256, 320];

    private const int StartStep = 60;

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
    [EndpointSummary("Where to play a track of the album, as GET /api/stream/tracks/{trackId}. HLS only.")]
    [ProducesResponseType<StreamDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<ApiError>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<StreamDto>> SharedStream(string token, Guid key, [FromQuery] string? delivery,
        [FromQuery] string? codecs, [FromQuery] string? quality, [FromQuery] int start = 0)
    {
        var parsed = DeliveryResolver.Parse(delivery, codecs, quality, isDownload: false);
        if (parsed.Options is not { } options)
            return BadRequest(new ApiError(parsed.Error!));
        // A file's link is signed and lives on after the link is disabled
        if (options.Delivery == DeliveryMode.Original || !Bitrates.Contains(options.AacBitrate))
            return BadRequest(new ApiError("Use HLS, and AAC at 128, 192, 256 or 320 kbps."));
        if (await albums.Track(Link, key) is not { } track)
            return Gone();
        if (await deliveries.GetSourceCodec(track) is not { } codec)
            return StatusCode(StatusCodes.Status500InternalServerError, new ApiError("The server can't read this track's audio."));
        var resolution = DeliveryResolver.Resolve(codec, options);
        if (resolution.Plan == null)
            return UnprocessableEntity(new ApiError(resolution.Error!));

        try
        {
            // Whole minutes: each start is a transcode of its own
            var stream = await deliveries.CreateStream(track, resolution.Plan, options, NoSignedLinks, start / StartStep * StartStep);
            var streamKey = streams.Add(token, stream.TranscodeId!.Value);
            return stream with { Link = $"/api/shared/{token}/hls/{streamKey}/{stream.Link.Split('/')[^1]}", TranscodeId = null };
        }
        catch (EncoderUnavailableException e)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError(e.Message));
        }
        catch (Exception e) when (e is ApplicationException or ArgumentException)
        {
            logger.LogError(e, "Couldn't start the stream for shared track {TrackId}", track.Id);
            return StatusCode(StatusCodes.Status500InternalServerError, new ApiError("Couldn’t start this track. Check the server log."));
        }
    }

    [HttpGet("hls/{stream:guid}/{fileName}")]
    [EndpointSummary("The playlist and the audio of a stream this link gave out.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> SharedHlsFile(string token, Guid stream, string fileName)
    {
        if (streams.JobOf(token, stream) is not { } jobId)
            return NotFound(new ApiError("HLS file not found."));
        transcoder.MarkAccessed(jobId);
        return await HlsFiles.Open(jobId, fileName, Response, logger);
    }

    [HttpGet("tracks/{key:guid}/file")]
    [SharedDownload]
    [EndpointSummary("Downloads a track's stored file, when the link has downloads.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> DownloadSharedTrack(string token, Guid key)
    {
        if (await albums.Track(Link, key) is not { } track || !System.IO.File.Exists(track.AudioFile.FilePath))
            return Gone();
        var path = track.AudioFile.FilePath;
        return PhysicalFile(path, MimeTypeHelper.GetMimeTypeForExtension(Path.GetExtension(path).ToLowerInvariant()), Path.GetFileName(path), enableRangeProcessing: true);
    }

    [HttpGet("file")]
    [SharedDownload]
    [EndpointSummary("Downloads the album as a zip of its stored files, when the link has downloads.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult> DownloadSharedAlbum(string token)
    {
        var files = (await albums.Files(Link)).Where(f => System.IO.File.Exists(f.Path)).ToList();
        if (files.Count == 0)
            return Gone();
        return new ZipResult(files, await albums.AlbumName(Link));
    }

    private static readonly DeliveryLinkContext NoSignedLinks =
        new("", (_, _) => throw new InvalidOperationException("A shared album has no signed links."));

    private NotFoundObjectResult Gone() => NotFound(new ApiError(SharedLinkFilter.Gone));

    /// <summary>Writes the zip while it is sent. An error halfway ends the connection, so the browser says that it failed.</summary>
    private sealed class ZipResult(IReadOnlyList<SharedFile> files, string album) : ActionResult
    {
        public override async Task ExecuteResultAsync(ActionContext context)
        {
            var http = context.HttpContext;
            http.Response.ContentType = "application/zip";
            var header = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("attachment");
            header.SetHttpFileName($"{string.Join("_", album.Split(['/', '\\', ':', '*', '?', '"', '<', '>', '|']))}.zip");
            http.Response.Headers.ContentDisposition = header.ToString();
            await SharedAlbumService.WriteZip(files, http.Response.Body, http.RequestAborted);
        }
    }
}
