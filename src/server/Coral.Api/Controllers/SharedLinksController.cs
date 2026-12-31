using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services.Sharing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The links that let anyone play one album without an account. What a visitor calls: SharedAlbumController.</summary>
[Route("api/shared-links")]
[ApiController]
[Authorize]
[AdminOnly]
[Produces("application/json")]
[ProducesResponseType<ApiError>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
public class SharedLinksController(SharedLinkService links) : ControllerBase
{
    private static readonly int?[] DayChoices = [null, 7, 30];

    [HttpGet]
    [EndpointSummary("The links that work now, the newest first.")]
    [ProducesResponseType<List<SharedLinkDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<SharedLinkDto>>> SharedLinks() => await links.List();

    [HttpPost]
    [EndpointSummary("Makes the album's link. An album that has one keeps it, with these settings.")]
    [ProducesResponseType<SharedLinkDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SharedLinkDto>> CreateSharedLink(CreateSharedLinkRequest request)
    {
        if (!DayChoices.Contains(request.Days))
            return WrongDays();
        var created = await links.Create(request);
        if (created.IsUnknownAlbum)
            return BadRequest(new ApiError("Unknown Album can’t be shared."));
        return created.Link is { } link ? link : NotFound(new ApiError("Album not found."));
    }

    [HttpPut("{id:guid}")]
    [EndpointSummary("Changes a link that works.")]
    [ProducesResponseType<SharedLinkDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SharedLinkDto>> ChangeSharedLink(Guid id, ChangeSharedLinkRequest request)
    {
        if (!DayChoices.Contains(request.Days))
            return WrongDays();
        return await links.Change(id, request) is { } link ? link : NoLink();
    }

    [HttpDelete("{id:guid}")]
    [EndpointSummary("Disables a link at once, also for music and downloads that are running.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DisableSharedLink(Guid id) => await links.Disable(id) ? NoContent() : NoLink();

    [HttpPost("{id:guid}/restore")]
    [EndpointSummary("Undo: a disabled link works again, until the album gets a new one.")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RestoreSharedLink(Guid id) => await links.Restore(id) ? NoContent() : NoLink();

    private BadRequestObjectResult WrongDays() => BadRequest(new ApiError("A link ends after 7 or 30 days, or never."));

    private NotFoundObjectResult NoLink() => NotFound(new ApiError("Link not found."));
}
