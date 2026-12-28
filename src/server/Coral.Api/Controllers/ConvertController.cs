using Coral.Dto;
using Coral.Dto.Models;
using Coral.Encoders;
using Coral.Services.Converting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// Convert: an app asks what it needs to name the new files, then fetches each one as it is made and stores it itself.
/// </summary>
[Route("api/convert/tracks")]
[ApiController]
[Authorize]
public class ConvertController(ConvertService convert, ILogger<ConvertController> logger) : ControllerBase
{
    private const string AnyFile = "application/octet-stream";

    [HttpPost]
    [EndpointSummary("The tags, the file name and the other files of the tracks to convert, in the order asked for.")]
    [ProducesResponseType<List<ConvertTrackDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<ConvertTrackDto>>> ConvertTracks(ConvertTracksRequestDto request, CancellationToken cancellationToken) =>
        Ok(await convert.Tracks(request, cancellationToken));

    [HttpGet("{trackId:guid}/file")]
    [EndpointSummary("Makes a track's new file and sends it. Closing the connection stops the work.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult> ConvertTrack(Guid trackId, [FromQuery] ConvertOptionsDto options, CancellationToken cancellationToken)
    {
        if (ConvertService.Problem(options) is { } problem)
            return BadRequest(new ApiError(problem));
        try
        {
            if (await convert.Make(trackId, options, cancellationToken) is not { } file)
                return NotFound(new ApiError("Coral can’t read this file."));
            return File(new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920,
                FileOptions.Asynchronous | (file.Temporary ? FileOptions.DeleteOnClose : FileOptions.None)), AnyFile);
        }
        catch (EncoderUnavailableException e)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiError(e.Message));
        }
        catch (Exception e) when (e is ApplicationException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogError(e, "Couldn't convert track {TrackId}", trackId);
            return StatusCode(StatusCodes.Status500InternalServerError, new ApiError("Couldn’t convert this track. Check the server log."));
        }
    }

    [HttpGet("{trackId:guid}/other/{name}")]
    [EndpointSummary("A picture or a text next to the track, by its name.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ConvertOtherFile(Guid trackId, string name, CancellationToken cancellationToken) =>
        await convert.OtherFile(trackId, name, cancellationToken) is { } path
            ? File(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), AnyFile)
            : NotFound(new ApiError("Coral has no such file."));

    [HttpGet("{trackId:guid}/beside/{name}")]
    [EndpointSummary("Whether an app's unfinished file is in the track's folder: the app is then about to write over the source.")]
    [ProducesResponseType<bool>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<bool>> IsBesideTrack(Guid trackId, string name, CancellationToken cancellationToken) =>
        await convert.IsBeside(trackId, name, cancellationToken) is { } beside ? beside : NotFound(new ApiError("Coral can’t look into this folder."));
}
