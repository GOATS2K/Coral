using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services.Tagging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The tag editor: tags, file names from tags, tags from file names, covers and undo. Admins only.</summary>
[Route("api/tracks")]
[ApiController]
[Authorize]
[AdminOnly]
public class TrackTagsController(TagEditService tags) : ControllerBase
{
    public record TrackIdsRequestDto(List<Guid> TrackIds);

    public record CoverRemoveDto(List<Guid> TrackIds, SaveTarget SaveTo = SaveTarget.Files);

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
    public Task<ActionResult<TagsSaveResultDto>> SaveTrackTags(Guid trackId, TagsSaveDto request, CancellationToken cancellationToken) =>
        Save([new TrackTagsChangeDto(trackId, request.Tags, request.Stamp)], request.SaveTo, cancellationToken);

    [HttpPatch("tags")]
    [EndpointSummary("Changes the tags of several tracks, each with its own changes: one save, one undo, a result per file.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<TagsSaveResultDto>> SaveTags(TagsBatchSaveDto request, CancellationToken cancellationToken) =>
        Save(request.Tracks, request.SaveTo, cancellationToken, request.Remember);

    private async Task<ActionResult<TagsSaveResultDto>> Save(List<TrackTagsChangeDto> changes, SaveTarget saveTo, CancellationToken cancellationToken,
        bool remember = true)
    {
        if (saveTo == SaveTarget.Folder)
            return BadRequest(new ApiError("Tags go into the files or into Coral."));
        try
        {
            return Ok(await tags.Save(UserId, changes, saveTo, cancellationToken, remember));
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

    [HttpPost("rename/preview")]
    [EndpointSummary("Every file's new name and folder from a template, before anything changes.")]
    [ProducesResponseType<RenamePreviewDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RenamePreviewDto>> PreviewRename(RenameRequestDto request, CancellationToken cancellationToken) =>
        Ok(await tags.PreviewRename(request, cancellationToken));

    [HttpPost("rename")]
    [EndpointSummary("Renames (and moves) files after a template. Never over another file, never out of the music folder.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TagsSaveResultDto>> Rename(RenameRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await tags.Rename(UserId, request, cancellationToken));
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

    [HttpPost("tags/from-names/preview")]
    [EndpointSummary("The tags a template reads out of each file name, after find and replace and casing.")]
    [ProducesResponseType<FromNamesPreviewDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FromNamesPreviewDto>> PreviewFromNames(FromNamesRequestDto request, CancellationToken cancellationToken) =>
        Ok(await tags.FromNames(request, cancellationToken));

    [HttpPost("tags/credits/preview")]
    [EndpointSummary("The main artists, guests and remixers Coral reads from an artist and a title, as the scan will.")]
    [ProducesResponseType<List<CreditDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<CreditDto>>> PreviewCredits(CreditsRequestDto request, CancellationToken cancellationToken) =>
        Ok(await tags.Credits(request.Artist, request.Title, cancellationToken));

    [HttpPost("cover/targets")]
    [EndpointSummary("Where a cover for these tracks can go: Folder only when they are one album alone in its folder.")]
    [ProducesResponseType<CoverTargetsDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CoverTargetsDto>> CoverTargets(TrackIdsRequestDto request, CancellationToken cancellationToken) =>
        Ok(await tags.CoverTargets(request.TrackIds, cancellationToken));

    [HttpPut("cover")]
    [EndpointSummary("Saves a new cover for the tracks: into the files, the album's folder, or only into Coral.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [RequestSizeLimit(64 * 1024 * 1024)]
    public async Task<ActionResult<TagsSaveResultDto>> SaveCover(IFormFile picture, [FromForm] List<Guid> trackIds,
        [FromForm] SaveTarget saveTo, CancellationToken cancellationToken)
    {
        await using var stream = picture.OpenReadStream();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken);
        return await Cover(trackIds, memory.ToArray(), saveTo, cancellationToken);
    }

    [HttpDelete("cover")]
    [EndpointSummary("Removes the tracks' cover: from the files, the album's folder, or the one only in Coral.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public Task<ActionResult<TagsSaveResultDto>> RemoveCover(CoverRemoveDto request, CancellationToken cancellationToken) =>
        Cover(request.TrackIds, null, request.SaveTo, cancellationToken);

    private async Task<ActionResult<TagsSaveResultDto>> Cover(List<Guid> trackIds, byte[]? picture, SaveTarget saveTo, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await tags.SaveCover(UserId, trackIds, picture, saveTo, cancellationToken));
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
        catch (InvalidOperationException e)
        {
            return BadRequest(new ApiError(e.Message));
        }
    }

    [HttpPost("tags/undo")]
    [EndpointSummary("Takes back the user's last save of tags, names or cover. A file changed since is left as it is.")]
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
    [EndpointSummary("How far the user's save or rename is: \"38 of 200\". 204 when none runs.")]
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
