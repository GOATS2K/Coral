using AutoMapper;
using Coral.Database;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Helpers;

/// <summary>Artwork for playlists, which have none of their own.</summary>
public static class PlaylistArtwork
{
    public const int MosaicSize = 4;

    /// <summary>
    /// Each playlist's mosaic: the artwork of its first four different albums that have artwork, in playlist order.
    /// Playlists without any are left out.
    /// </summary>
    public static async Task<Dictionary<Guid, List<ArtworkDto>>> Mosaics(
        CoralDbContext context, IMapper mapper, IReadOnlyCollection<Guid> playlistIds)
    {
        var albumsInOrder = await context.PlaylistTracks
            .Where(pt => playlistIds.Contains(pt.PlaylistId) && pt.Track.Album.Artwork != null)
            .OrderBy(pt => pt.Position)
            .Select(pt => new { pt.PlaylistId, pt.Track.AlbumId })
            .ToListAsync();
        var mosaicAlbums = albumsInOrder
            .GroupBy(a => a.PlaylistId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.AlbumId).Distinct().Take(MosaicSize).ToList());

        var artworks = await ByAlbum(context, mapper, mosaicAlbums.Values.SelectMany(a => a));
        return mosaicAlbums.ToDictionary(m => m.Key, m => m.Value.Select(albumId => artworks[albumId]).ToList());
    }

    /// <summary>The artwork of each album that has one.</summary>
    public static async Task<Dictionary<Guid, ArtworkDto>> ByAlbum(
        CoralDbContext context, IMapper mapper, IEnumerable<Guid> albumIds)
    {
        var ids = albumIds.Distinct().ToList();
        var artworks = await context.Artworks
            .Where(a => ids.Contains(a.AlbumId))
            .ToListAsync();
        return artworks
            .GroupBy(a => a.AlbumId)
            .ToDictionary(g => g.Key, g => mapper.Map<ArtworkDto>(g.First()));
    }
}
