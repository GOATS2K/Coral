using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>
/// Settings › Artist names (W19, admins only): suggestions, merges and never-split names. Nothing changes until an
/// admin chooses; music files are never changed.
/// </summary>
[Route("api/artists")]
[ApiController]
[Authorize]
[AdminOnly]
public class ArtistNamesController : ControllerBase
{
    /// <summary>The error data of a never-split name no artist tag contains.</summary>
    public const string NoMatchingTags = "noMatchingTags";

    private readonly IArtistNamesService _artistNames;

    public ArtistNamesController(IArtistNamesService artistNames)
    {
        _artistNames = artistNames;
    }

    /// <summary>Every suggestion, with their count (the value Settings shows).</summary>
    [HttpGet("name-suggestions")]
    public async Task<ActionResult<ArtistNameSuggestionsDto>> ArtistNameSuggestions() =>
        Ok(await _artistNames.GetSuggestions());

    /// <summary>Same name, different spelling: groups of artists that may be one artist.</summary>
    [HttpGet("duplicates")]
    public async Task<ActionResult<List<ArtistSpellingGroupDto>>> DuplicateArtists() =>
        Ok(await _artistNames.GetSpellingGroups());

    /// <summary>Often credited together: names the indexer splits ("Pola &amp; Bryson"), most shared tracks first.</summary>
    [HttpGet("co-credits")]
    public async Task<ActionResult<List<ArtistCoCreditDto>>> ArtistCoCredits() =>
        Ok(await _artistNames.GetCoCredits());

    /// <summary>
    /// Keep apart: stop suggesting a spelling group or a name credited together (either kind of id). Returns the rule's
    /// id for Undo; the same id when it's already kept apart.
    /// </summary>
    [HttpPost("duplicates/keep-apart")]
    [ProducesResponseType<KeepApartResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<KeepApartResultDto>> KeepArtistsApart([FromBody] KeepApartRequest request) =>
        await _artistNames.KeepApart(request.Id) is { } ruleId
            ? Ok(new KeepApartResultDto(ruleId))
            : BadRequest(new ApiError("This suggestion is gone. Reload the list."));

    /// <summary>
    /// Preview a merge (wizard step 3): every release of the chosen artists, newest first, with the artist name it shows
    /// today and whether that changes. Saves nothing; fails as the merge would.
    /// </summary>
    [HttpPost("merge/preview")]
    [ProducesResponseType<MergePreviewDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MergePreviewDto>> PreviewMergeArtists([FromBody] MergeArtistsRequest request)
    {
        var result = await _artistNames.PreviewMerge(request.KeepId, request.MergeIds);
        return result.Outcome == ArtistNamesOutcome.Done ? Ok(result.Preview) : Failure(result);
    }

    /// <summary>Undo Keep apart: the suggestion comes back (when the library still has it).</summary>
    [HttpDelete("duplicates/keep-apart/{ruleId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UndoKeepArtistsApart(Guid ruleId) =>
        await _artistNames.UndoKeepApart(ruleId)
            ? NoContent()
            : NotFound(new ApiError("There’s nothing to undo."));

    /// <summary>Merge artists: the merged ones are credited as the kept one, on this and every later scan.</summary>
    [HttpPost("merge")]
    [ProducesResponseType<MergeArtistsResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MergeArtistsResultDto>> MergeArtists([FromBody] MergeArtistsRequest request)
    {
        var result = await _artistNames.Merge(request.KeepId, request.MergeIds);
        return result.Outcome == ArtistNamesOutcome.Done
            ? Ok(new MergeArtistsResultDto(result.RuleId, result.Artist!))
            : Failure(result);
    }

    /// <summary>
    /// Make one artist: tags containing the name are never split into separate artists again. When no track's artist
    /// tag contains it, nothing is saved: 404 with an ApiError whose data is "noMatchingTags".
    /// </summary>
    [HttpPost("no-split")]
    [ProducesResponseType<NeverSplitResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError<string>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NeverSplitResultDto>> NeverSplitArtist([FromBody] NeverSplitRequest request)
    {
        var result = await _artistNames.NeverSplit(request.Name ?? string.Empty, request.MergeIds ?? []);
        return result.Outcome == ArtistNamesOutcome.Done
            ? Ok(new NeverSplitResultDto(result.RuleId, result.Artist!))
            : Failure(result);
    }

    /// <summary>The Done list: merges, never-split names and kept-apart suggestions, newest first.</summary>
    [HttpGet("merges")]
    public async Task<ActionResult<List<ArtistNameRuleDto>>> ArtistMerges() =>
        Ok(await _artistNames.GetRules());

    /// <summary>Unmerge (or Undo): the merged artists come back as they were, with their ids and favourites.</summary>
    [HttpDelete("merges/{mergeId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UnmergeArtists(Guid mergeId) =>
        await _artistNames.Undo(mergeId, ArtistNameRuleKind.Merge)
            ? NoContent()
            : NotFound(new ApiError("Merge not found."));

    /// <summary>Split again (or Undo): removes a never-split name; its tracks go back to the separate artists.</summary>
    [HttpDelete("no-split/{ruleId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> SplitArtistAgain(Guid ruleId) =>
        await _artistNames.Undo(ruleId, ArtistNameRuleKind.NoSplit)
            ? NoContent()
            : NotFound(new ApiError("There’s nothing to undo."));

    private ActionResult Failure(ArtistNamesResult result) => result.Outcome switch
    {
        ArtistNamesOutcome.NoMatchingTags => NotFound(new ApiError<string>(result.Error!, NoMatchingTags)),
        ArtistNamesOutcome.NotFound => NotFound(new ApiError(result.Error!)),
        _ => BadRequest(new ApiError(result.Error!)),
    };
}
