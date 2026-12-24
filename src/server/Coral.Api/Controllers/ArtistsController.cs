using Coral.Dto;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/artists")]
[ApiController]
[Authorize]
public class ArtistsController : ControllerBase
{
    private readonly ILibraryService _libraryService;
    private readonly IArtistListService _artistListService;
    private readonly IArtistNamesService _artistNames;

    public ArtistsController(
        ILibraryService libraryService,
        IArtistListService artistListService,
        IArtistNamesService artistNames)
    {
        _libraryService = libraryService;
        _artistListService = artistListService;
        _artistNames = artistNames;
    }

    /// <summary>
    /// The library's artists, each with its release count and artwork. A large limit returns them all. With search,
    /// only artists whose name (or a spelling merged into them) contains it, as the Merge with… picker uses.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<PaginatedQuery<ArtistListItemDto>>> Artists(
        [FromQuery] int limit = 10,
        [FromQuery] int offset = 0,
        [FromQuery] ArtistSort sort = ArtistSort.Default,
        [FromQuery] string? search = null)
    {
        var result = await _artistListService.GetArtists(offset, limit, sort, search);
        return Ok(result);
    }

    [HttpGet]
    [Route("{artistId}")]
    [ProducesResponseType<ArtistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ArtistDto>> Artist(Guid artistId)
    {
        // A merged-away artist's id opens the artist it was merged into
        var artist = await _libraryService.GetArtist(await _artistNames.ResolveArtistId(artistId) ?? artistId);
        return artist != null ? Ok(artist) : NotFound(new ApiError("Artist not found."));
    }

    /// <summary>
    /// The artist's releases with their tracks, in the artist page's order (Albums, EPs, Singles, Featured in, Remixer
    /// in, Appears in, each newest first), up to 100 at a time.
    /// </summary>
    [HttpGet]
    [Route("{artistId}/discography")]
    [ProducesResponseType<PaginatedQuery<AlbumDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaginatedQuery<AlbumDto>>> Discography(Guid artistId, [FromQuery] int offset = 0, [FromQuery] int limit = 20)
    {
        var page = await _libraryService.GetDiscography(await _artistNames.ResolveArtistId(artistId) ?? artistId, offset, limit);
        return page != null ? Ok(page) : NotFound(new ApiError("Artist not found."));
    }
}
