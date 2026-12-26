using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services.Tagging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The tag editor: reading and saving tags, and undo. Admins only.</summary>
[Route("api/tracks")]
[ApiController]
[Authorize]
[AdminOnly]
public class TrackTagsController(TagEditService tags) : ControllerBase
{
    public record TrackIdsRequestDto(List<Guid> TrackIds);

    private Guid UserId => Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet("{trackId:guid}/tags")]
    [EndpointSummary("A track's tags as the editor shows them: the file's, with the values only in Coral marked.")]
    [ProducesResponseType<TrackTagsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TrackTagsDto>> TrackTags(Guid trackId, CancellationToken cancellationToken)
    {
        var result = await tags.GetTags(trackId, cancellationToken);
        return result == null ? NotFound(new ApiError("Coral has no such track.")) : Ok(result);
    }

    [HttpPost("tags/read")]
    [EndpointSummary("The tags of several tracks, in the order asked for.")]
    [ProducesResponseType<List<TrackTagsDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<TrackTagsDto>>> ReadTags(TrackIdsRequestDto request, CancellationToken cancellationToken)
    {
        var result = new List<TrackTagsDto>();
        foreach (var id in request.TrackIds.Distinct())
        {
            if (await tags.GetTags(id, cancellationToken) is { } track)
                result.Add(track);
        }
        return Ok(result);
    }

    [HttpPatch("{trackId:guid}/tags")]
    [EndpointSummary("Changes a track's tags. A tag that isn't sent stays; null removes it.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TagsSaveResultDto>> SaveTrackTags(Guid trackId, TagsSaveDto request, CancellationToken cancellationToken) =>
        Save([new TrackTagsChangeDto(trackId, request.Tags, request.Stamp)], request.SaveTo, cancellationToken);

    [HttpPatch("tags")]
    [EndpointSummary("Changes the tags of several tracks, each with its own changes: one save, one undo, a result per file.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TagsSaveResultDto>> SaveTags(TagsBatchSaveDto request, CancellationToken cancellationToken) =>
        Save(request.Tracks, request.SaveTo, cancellationToken, request.Remember);

    [HttpPost("names/check")]
    [EndpointSummary("Which new file names can't be used, and why. Nothing changes.")]
    [ProducesResponseType<NamesCheckDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<NamesCheckDto>> CheckNames(TrackNamesDto request, CancellationToken cancellationToken) =>
        Answer(() => tags.CheckNames(request.Tracks, cancellationToken));

    [HttpPatch("names")]
    [EndpointSummary("Renames the files of several tracks, and moves them inside their music folder: one save, one undo, a result per file.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<TagsSaveResultDto>> RenameFiles(TrackNamesDto request, CancellationToken cancellationToken) =>
        Answer(() => tags.Rename(UserId, request.Tracks, cancellationToken));

    private Task<ActionResult<TagsSaveResultDto>> Save(List<TrackTagsChangeDto> changes, SaveTarget saveTo, CancellationToken cancellationToken,
        bool remember = true) =>
        Answer(() => tags.Save(UserId, changes, saveTo, cancellationToken, remember));

    private async Task<ActionResult<T>> Answer<T>(Func<Task<T>> work)
    {
        try
        {
            return Ok(await work());
        }
        catch (ArgumentException e)
        {
            return BadRequest(new ApiError(e.Message));
        }
        catch (TagEditException e)
        {
            // Taken back, or not done yet and tried again: the user sees which
            return Conflict(new ApiError(e.Message));
        }
    }

    [HttpPost("tags/credits/preview")]
    [EndpointSummary("The main artists, guests and remixers Coral reads from an artist and a title, as the scan will.")]
    [ProducesResponseType<List<CreditDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<CreditDto>>> PreviewCredits(CreditsRequestDto request, CancellationToken cancellationToken) =>
        Ok(await tags.Credits(request.Artist, request.Title, cancellationToken));

    [HttpPost("tags/undo")]
    [EndpointSummary("Takes back the user's last save of tags. A file changed since is left as it is.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TagsSaveResultDto>> UndoTags(CancellationToken cancellationToken)
    {
        try
        {
            var result = await tags.Undo(UserId, cancellationToken);
            return result == null ? NotFound(new ApiError("There is nothing to undo.")) : Ok(result);
        }
        catch (TagEditException e)
        {
            // Its record can't be read, or the last change isn't done yet: never "nothing to undo"
            return Conflict(new ApiError(e.Message));
        }
    }

    [HttpGet("tags/progress")]
    [EndpointSummary("How far the user's save is: \"38 of 200\". 204 when none runs.")]
    [ProducesResponseType<SaveProgressDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult<SaveProgressDto> SaveProgress() => tags.Progress(UserId) is { } progress ? Ok(progress) : NoContent();

    [HttpGet("tags/settings")]
    [EndpointSummary("The user's tag editor settings: where changes go, and their recent templates.")]
    [ProducesResponseType<TagEditorSettingsDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TagEditorSettingsDto>> TagSettings(CancellationToken cancellationToken) =>
        Ok(await tags.Settings(UserId, cancellationToken));

    [HttpPut("tags/settings")]
    [EndpointSummary("Saves the user's tag editor settings.")]
    [ProducesResponseType<TagEditorSettingsDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TagEditorSettingsDto>> SaveTagSettings(TagEditorSettingsDto request, CancellationToken cancellationToken) =>
        Ok(await tags.SaveSettings(UserId, request, cancellationToken));
}
