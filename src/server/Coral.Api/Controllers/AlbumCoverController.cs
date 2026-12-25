using System.Security.Claims;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services.Tagging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>An album's cover: replaced or removed for the whole album. Admins only. Undo is the tag editor's.</summary>
[Route("api/albums/{albumId:guid}/cover")]
[ApiController]
[Authorize]
[AdminOnly]
public class AlbumCoverController(TagEditService tags) : ControllerBase
{
    /// <param name="Picture">The new cover; none removes the cover.</param>
    /// <param name="TrackIds">"Save in Coral" for files that failed: only these tracks.</param>
    /// <param name="SaveId">The save those files failed in; one Undo then takes back both.</param>
    public record AlbumCoverSaveDto(CoverTarget SaveTo, IFormFile? Picture = null, List<Guid>? TrackIds = null, string? SaveId = null);

    [HttpGet]
    [EndpointSummary("Where the album's cover can be saved.")]
    [ProducesResponseType<AlbumCoverDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AlbumCoverDto>> AlbumCover(Guid albumId, CancellationToken cancellationToken) =>
        Ok(new AlbumCoverDto(await tags.OffersFolder(albumId, cancellationToken)));

    [HttpPut]
    [EndpointSummary("Replaces the album's cover, or removes it when no picture is sent. A result per file.")]
    [ProducesResponseType<TagsSaveResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TagsSaveResultDto>> SaveAlbumCover(Guid albumId, [FromForm] AlbumCoverSaveDto request, CancellationToken cancellationToken)
    {
        using var picture = new MemoryStream();
        if (request.Picture != null)
            await request.Picture.CopyToAsync(picture, cancellationToken);
        try
        {
            var userId = Guid.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);
            var result = await tags.SaveCover(userId, albumId, request.Picture == null ? null : picture.ToArray(), request.SaveTo,
                request.TrackIds is { Count: > 0 } ids ? ids : null, request.SaveId, cancellationToken);
            return result == null ? NotFound(new ApiError("Coral has no such album.")) : Ok(result);
        }
        catch (ArgumentException e)
        {
            return BadRequest(new ApiError(e.Message));
        }
        catch (TagEditException e)
        {
            return Conflict(new ApiError(e.Message));
        }
    }
}
