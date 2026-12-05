using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/favorites")]
[ApiController]
[Authorize]
public class FavoritesController : ControllerBase
{
    private readonly IFavoritesService _favoritesService;
    private readonly IPlaylistService _playlistService;
    private readonly IArtistListService _artistListService;

    public FavoritesController(
        IFavoritesService favoritesService,
        IPlaylistService playlistService,
        IArtistListService artistListService)
    {
        _artistListService = artistListService;
        _favoritesService = favoritesService;
        _playlistService = playlistService;
    }

    [HttpGet("summary")]
    [EndpointSummary("How many tracks, albums and artists are favourited.")]
    [ProducesResponseType<FavoritesSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FavoritesSummaryDto>> FavoritesSummary()
    {
        return Ok(await _favoritesService.GetSummary());
    }

    // Track favorites

    [HttpGet]
    [Route("tracks")]
    public async Task<ActionResult<PlaylistDto>> FavoriteTracks()
    {
        var playlist = await _favoritesService.GetAllTracks();
        return Ok(playlist);
    }

    [HttpPost]
    [Route("tracks/{trackId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> FavoriteTrack(Guid trackId) =>
        ToResponse(await _favoritesService.AddTrack(trackId), "No track has that id.");

    [HttpDelete]
    [Route("tracks/{trackId}")]
    public async Task<ActionResult> RemoveFavoriteTrack(Guid trackId)
    {
        await _favoritesService.RemoveTrack(trackId);
        return Ok();
    }

    [HttpPut]
    [Route("tracks/{playlistTrackId}/reorder")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> ReorderFavoriteTrack(Guid playlistTrackId, [FromBody] int newPosition) =>
        await _playlistService.ReorderTrack(playlistTrackId, newPosition)
            ? Ok()
            : NotFound(new ApiError("No liked-songs entry has that id."));

    // Album favorites

    [HttpGet]
    [Route("albums")]
    public async Task<ActionResult<List<SimpleAlbumDto>>> FavoriteAlbums()
    {
        var albums = await _favoritesService.GetAllAlbums();
        return Ok(albums);
    }

    [HttpPost]
    [Route("albums/{albumId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> FavoriteAlbum(Guid albumId) =>
        ToResponse(await _favoritesService.AddAlbum(albumId), "No album has that id.");

    [HttpDelete]
    [Route("albums/{albumId}")]
    public async Task<ActionResult> RemoveFavoriteAlbum(Guid albumId)
    {
        await _favoritesService.RemoveAlbum(albumId);
        return Ok();
    }

    // Artist favorites

    [HttpGet]
    [Route("artists")]
    public async Task<ActionResult<List<ArtistListItemDto>>> FavoriteArtists()
    {
        var artists = await _artistListService.GetFavoriteArtists();
        return Ok(artists);
    }

    [HttpPost]
    [Route("artists/{artistId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> FavoriteArtist(Guid artistId) =>
        ToResponse(await _favoritesService.AddArtist(artistId), "No artist has that id.",
            "Various Artists can't be a favourite artist.");

    [HttpDelete]
    [Route("artists/{artistId}")]
    public async Task<ActionResult> RemoveFavoriteArtist(Guid artistId)
    {
        await _favoritesService.RemoveArtist(artistId);
        return Ok();
    }

    private ActionResult ToResponse(FavoriteResult result, string notFound, string? notAllowed = null) => result switch
    {
        FavoriteResult.Added => Ok(),
        FavoriteResult.NotFound => NotFound(new ApiError(notFound)),
        _ => BadRequest(new ApiError(notAllowed ?? "Can't be a favourite.")),
    };
}
