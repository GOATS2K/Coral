using Coral.Dto.Mapping;
using Coral.Dto;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Helpers;
using Coral.Services.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace Coral.Api.Controllers;

[Route("api/albums")]
[ApiController]
[Authorize]
public class AlbumsController : ControllerBase
{
    private readonly ILibraryService _libraryService;
    private readonly IPaginationService _paginationService;
    private readonly IArtworkMappingHelper _artworkMappingHelper;
    private readonly IMemoryCache _memoryCache;
    private readonly IAnalysisRequests _analysisRequests;

    public AlbumsController(
        ILibraryService libraryService,
        IPaginationService paginationService,
        IArtworkMappingHelper artworkMappingHelper,
        IMemoryCache memoryCache,
        IAnalysisRequests analysisRequests)
    {
        _libraryService = libraryService;
        _paginationService = paginationService;
        _artworkMappingHelper = artworkMappingHelper;
        _memoryCache = memoryCache;
        _analysisRequests = analysisRequests;
    }

    [HttpGet]
    public async Task<ActionResult<PaginatedQuery<SimpleAlbumDto>>> Albums(
        [FromQuery] int limit = 10,
        [FromQuery] int offset = 0)
    {
        var result = await _paginationService.PaginateQuery<Album, SimpleAlbumDto>(DtoMapper.ProjectToSimpleAlbumDto, offset, limit);
        await _artworkMappingHelper.MapArtworksToAlbums(result.Data);
        return Ok(result);
    }

    [HttpGet]
    [Route("all")]
    public async IAsyncEnumerable<SimpleAlbumDto> AllAlbums()
    {
        await foreach (var album in _libraryService.GetAlbums())
        {
            yield return album;
        }
    }

    [HttpGet]
    [Route("recently-added")]
    public async Task<ActionResult<List<SimpleAlbumDto>>> RecentlyAddedAlbums()
    {
        var albums = await _libraryService.GetRecentlyAddedAlbums();
        return Ok(albums);
    }

    [HttpGet]
    [Route("{albumId}")]
    [ProducesResponseType<AlbumDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlbumDto>> Album(Guid albumId)
    {
        var album = await _libraryService.GetAlbum(albumId);
        if (album == null)
        {
            return NotFound(new ApiError("Album not found."));
        }

        return album;
    }

    [HttpGet]
    [Route("{albumId}/tracks")]
    [ProducesResponseType<List<SimpleTrackDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<SimpleTrackDto>>> AlbumTracks(Guid albumId)
    {
        var album = await _libraryService.GetAlbum(albumId);
        if (album == null)
        {
            return NotFound(new ApiError("Album not found."));
        }

        return Ok(album.Tracks);
    }

    [HttpGet]
    [Route("{albumId}/recommendations")]
    [ProducesResponseType<List<AlbumRecommendationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<List<AlbumRecommendationDto>>> RecommendationsForAlbum(Guid albumId)
    {
        var cacheKey = HistoryService.AlbumRecommendationsCacheKey(albumId);

        if (_memoryCache.TryGetValue<List<AlbumRecommendationDto>>(cacheKey, out var cachedRecommendations))
        {
            if (cachedRecommendations != null)
            {
                return Ok(cachedRecommendations);
            }
        }

        var recommendations = await _libraryService.GetRecommendationsForAlbum(albumId);

        if (recommendations.Count == 0)
            return NotFound(new ApiError("No recommendations for this album."));

        var cacheOptions = new MemoryCacheEntryOptions
        {
            SlidingExpiration = TimeSpan.FromHours(2),
            Size = 1
        };

        _memoryCache.Set(cacheKey, recommendations, cacheOptions);

        return Ok(recommendations);
    }

    [HttpPost]
    [Route("{albumId}/analyse")]
    [AdminOnly]
    [EndpointSummary("Analyses the album's tracks again: key, BPM, mood and embedding. A key or BPM from a tag stays. Tracks shorter than 1 minute or longer than 15 are left out.")]
    [ProducesResponseType<AnalysisQueuedDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ApiError>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AnalysisQueuedDto>> AnalyseAlbum(Guid albumId)
    {
        var queued = await _analysisRequests.AnalyseAlbum(albumId, HttpContext.RequestAborted);
        return queued == null
            ? NotFound(new ApiError("This album isn’t in the library."))
            : Accepted(new AnalysisQueuedDto { Tracks = queued.Value });
    }
}
