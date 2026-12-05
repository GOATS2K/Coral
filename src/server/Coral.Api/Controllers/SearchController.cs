using Coral.Dto;
using Coral.Services;
using Coral.Services.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/search")]
[ApiController]
[Authorize]
[Produces("application/json")]
public class SearchController : ControllerBase
{
    private const int MaxLimit = 200;
    private readonly ISearchService _searchService;

    public SearchController(ISearchService searchService)
    {
        _searchService = searchService;
    }

    [HttpGet]
    [EndpointSummary("Search tracks, albums and artists, ranked by relevance.")]
    [EndpointDescription(
        "Every list is ranked over the whole match set. Tracks by bm25; albums: direct album matches, then the "
        + "albums of matching tracks; artists: direct name matches, then the artists of matching tracks. "
        + "type=All (default): tracks are paged by offset/limit, and artists, albums (the first `limit` of each) "
        + "and topResult come only on offset 0; totalRecords/availableRecords count tracks. "
        + "type=Tracks|Albums|Artists: only that list, paged by offset/limit; totalRecords/availableRecords count it. "
        + "totalArtists/totalAlbums/totalTracks always give each list's full size. "
        + "topResult: the first name match by: exact name (artist, then album, then track), then every query word "
        + "starting a word of the name (same order), else the best track, album or artist.")]
    [ProducesResponseType<PaginatedCustomData<SearchResult>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PaginatedCustomData<SearchResult>>> Search(
        [FromQuery] string query,
        [FromQuery] int offset = 0,
        [FromQuery] int limit = 100,
        [FromQuery] SearchType type = SearchType.All)
    {
        if (offset < 0 || limit < 1 || limit > MaxLimit)
        {
            return BadRequest(new ApiError($"offset must be 0 or more and limit between 1 and {MaxLimit}."));
        }

        var searchResult = await _searchService.Search(query, offset, limit, type);
        return Ok(searchResult);
    }
}
