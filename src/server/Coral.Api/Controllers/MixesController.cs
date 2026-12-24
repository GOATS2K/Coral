using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services.Mixes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>Mixes and their tracklists. Every user sees and edits the same ones.</summary>
[Route("api/mixes")]
[ApiController]
[Authorize]
public class MixesController(IMixService mixes) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("The mixes that have a tracklist, and the long tracks that look like a mix.")]
    [ProducesResponseType<MixListDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MixListDto>> Mixes() => Ok(await mixes.List());

    [HttpGet("{trackId}")]
    [EndpointSummary("A mix with its tracklist.")]
    [ProducesResponseType<MixDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MixDto>> Mix(Guid trackId) =>
        await mixes.Get(trackId) is { } mix ? Ok(mix) : Answer(MixOutcome.NoTracklist);

    [HttpPost]
    [EndpointSummary("Makes tracklists for long tracks: Coral looks for the library's tunes in them, in the background.")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> MakeTracklists(List<Guid> trackIds) => Answer(await mixes.Make(trackIds), Accepted());

    [HttpPost("{trackId}/find")]
    [EndpointSummary("Looks for the tunes again. In a tracklist a user edited, only \"ID - ID\" lines get a name.")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> FindTracksAgain(Guid trackId) => Answer(await mixes.FindAgain(trackId), Accepted());

    [HttpPut("{trackId}/tunes")]
    [EndpointSummary("Saves the whole tracklist: every edit, an import, and Undo. 409 when it changed since the revision sent.")]
    [ProducesResponseType<MixDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MixDto>> SaveTunes(Guid trackId, MixTunesUpdateDto update)
    {
        var outcome = await mixes.Save(trackId, update);
        return outcome == MixOutcome.Done ? await Mix(trackId) : Answer(outcome);
    }

    [HttpPost("{trackId}/import")]
    [EndpointSummary("Reads a pasted tracklist and finds its tunes in the library. Saves nothing.")]
    [ProducesResponseType<MixImportDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MixImportDto>> ReadTracklist(Guid trackId, MixTextDto pasted) =>
        await mixes.Import(trackId, pasted.Text) is { } read ? Ok(read) : Answer(MixOutcome.NoTracklist);

    [HttpGet("{trackId}/text")]
    [EndpointSummary("The tracklist as text, one tune a line.")]
    [ProducesResponseType<MixTextDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MixTextDto>> TracklistText(Guid trackId) =>
        await mixes.Text(trackId) is { } text ? Ok(new MixTextDto { Text = text }) : Answer(MixOutcome.NoTracklist);

    [HttpDelete("{trackId}")]
    [EndpointSummary("Removes a tracklist, or hides the offer to make one. The lines stay stored: making it again brings them back.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveTracklist(Guid trackId) => Answer(await mixes.Hide(trackId), NoContent());

    [HttpPost("{trackId}/offer")]
    [EndpointSummary("Undo for a hidden offer: the track is offered again.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> OfferAgain(Guid trackId)
    {
        await mixes.OfferAgain(trackId);
        return NoContent();
    }

    [HttpGet("/api/tracks/{trackId}/mixes")]
    [EndpointSummary("The mixes a track plays in, and when.")]
    [ProducesResponseType<List<MixAppearanceDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<MixAppearanceDto>>> MixesWithTrack(Guid trackId) => Ok(await mixes.MixesWith(trackId));

    private ActionResult Answer(MixOutcome outcome, ActionResult? done = null) => outcome switch
    {
        MixOutcome.Done => done ?? Ok(),
        MixOutcome.TrackNotFound => NotFound(new ApiError("Track not found.")),
        MixOutcome.TooShort => BadRequest(new ApiError("Only tracks over 15 minutes can have a tracklist.")),
        MixOutcome.BadTime => BadRequest(new ApiError("A start time is outside the mix.")),
        MixOutcome.Changed => Conflict(new ApiError("The tracklist changed. Try again.")),
        _ => NotFound(new ApiError("This track has no tracklist.")),
    };
}
