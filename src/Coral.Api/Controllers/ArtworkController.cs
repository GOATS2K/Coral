using Coral.Dto;
using Coral.Database.Models;
using Coral.Services;
using Coral.Services.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
public class ArtworkController : ControllerBase
{
    private readonly IArtworkService _artworkService;
    public ArtworkController(IArtworkService artworkService)
    {
        _artworkService = artworkService;
    }

    [HttpGet]
    public async Task<ActionResult> GetArtwork([FromQuery] Guid albumId, [FromQuery] ArtworkSize size)
    {
        var artworkPath = await _artworkService.GetAlbumArtwork(albumId, size);
        if (artworkPath == null || !System.IO.File.Exists(artworkPath)) return NotFound(new ApiError("Artwork not found."));
        return new PhysicalFileResult(artworkPath,
            MimeTypeHelper.GetMimeTypeForExtension(Path.GetExtension(artworkPath)));
    }

    [HttpGet]
    [Route("{artworkId}")]
    public async Task<ActionResult> ArtworkFromId(Guid artworkId, [FromQuery] ArtworkSize size = ArtworkSize.Original)
    {
        var artworkPath = await _artworkService.GetArtworkPath(artworkId, size);
        if (artworkPath == null || !System.IO.File.Exists(artworkPath)) return NotFound(new ApiError("Artwork not found."));
        return new PhysicalFileResult(artworkPath,
            MimeTypeHelper.GetMimeTypeForExtension(Path.GetExtension(artworkPath)));
    }
}