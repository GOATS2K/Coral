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

    public ArtistsController(
        ILibraryService libraryService,
        IArtistListService artistListService)
    {
        _libraryService = libraryService;
        _artistListService = artistListService;
    }

    /// <summary>The library's artists, each with its release count and artwork. A large limit returns them all.</summary>
    [HttpGet]
    public async Task<ActionResult<PaginatedQuery<ArtistListItemDto>>> Artists(
        [FromQuery] int limit = 10,
        [FromQuery] int offset = 0,
        [FromQuery] ArtistSort sort = ArtistSort.Default)
    {
        var result = await _artistListService.GetArtists(offset, limit, sort);
        return Ok(result);
    }

    [HttpGet]
    [Route("{artistId}")]
    [ProducesResponseType<ArtistDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ArtistDto>> Artist(Guid artistId)
    {
        var artist = await _libraryService.GetArtist(artistId);
        return artist != null ? Ok(artist) : NotFound(new ApiError("Artist not found."));
    }
}
