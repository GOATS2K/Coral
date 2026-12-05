using AutoMapper;
using AutoMapper.QueryableExtensions;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

public interface IFavoritesService
{
    Task<FavoriteResult> AddAlbum(Guid albumId);
    Task<FavoriteResult> AddTrack(Guid trackId);
    /// <summary>Favourites the artist. NotAllowed for "Various Artists", which is no artist to favourite.</summary>
    Task<FavoriteResult> AddArtist(Guid artistId);

    Task RemoveAlbum(Guid albumId);
    Task RemoveTrack(Guid trackId);
    Task RemoveArtist(Guid artistId);

    Task<List<SimpleAlbumDto>> GetAllAlbums();
    Task<PlaylistDto> GetAllTracks();
    Task<FavoritesSummaryDto> GetSummary();
}

/// <summary>The outcome of favouriting something. Favouriting twice is Added both times.</summary>
public enum FavoriteResult
{
    Added,
    NotFound,
    NotAllowed,
}

public class FavoritesService : IFavoritesService
{
    private readonly CoralDbContext _context;
    private readonly IMapper _mapper;
    private readonly IArtworkMappingHelper _artworkMappingHelper;
    private readonly IPlaylistService _playlistService;

    public FavoritesService(CoralDbContext context, IMapper mapper, IArtworkMappingHelper artworkMappingHelper, IPlaylistService playlistService)
    {
        _context = context;
        _mapper = mapper;
        _artworkMappingHelper = artworkMappingHelper;
        _playlistService = playlistService;
    }

    public async Task<FavoriteResult> AddAlbum(Guid albumId)
    {
        if (!await _context.Albums.AnyAsync(a => a.Id == albumId))
            return FavoriteResult.NotFound;
        if (await _context.FavoriteAlbums.AnyAsync(a => a.AlbumId == albumId))
            return FavoriteResult.Added;

        await _context.FavoriteAlbums.AddAsync(new FavoriteAlbum {AlbumId = albumId});
        await _context.SaveChangesAsync();
        return FavoriteResult.Added;
    }

    public async Task<FavoriteResult> AddTrack(Guid trackId) =>
        await _playlistService.AddTrackToLikedSongs(trackId) ? FavoriteResult.Added : FavoriteResult.NotFound;

    public async Task<FavoriteResult> AddArtist(Guid artistId)
    {
        var name = await _context.Artists.Where(a => a.Id == artistId).Select(a => a.Name).FirstOrDefaultAsync();
        if (name == null)
            return FavoriteResult.NotFound;
        if (name.ToLower() == Indexer.AlbumIdentity.VariousArtists.ToLower())
            return FavoriteResult.NotAllowed;
        if (await _context.FavoriteArtists.AnyAsync(a => a.ArtistId == artistId))
            return FavoriteResult.Added;

        await _context.FavoriteArtists.AddAsync(new FavoriteArtist {ArtistId = artistId});
        await _context.SaveChangesAsync();
        return FavoriteResult.Added;
    }

    /// <summary>
    /// Removes favourites of "Various Artists" (the user: "VA is not a valid artist"; the artist lists leave it out).
    /// Run at startup; returns how many went.
    /// </summary>
    public static Task<int> RemoveVariousArtistsFavorites(CoralDbContext context)
    {
        var variousArtists = Indexer.AlbumIdentity.VariousArtists.ToLower();
        return context.FavoriteArtists
            .Where(f => f.Artist.Name.ToLower() == variousArtists)
            .ExecuteDeleteAsync();
    }

    public async Task RemoveAlbum(Guid albumId)
    {
        await _context.FavoriteAlbums.Where(t => t.AlbumId == albumId).ExecuteDeleteAsync();
        await _context.SaveChangesAsync();
    }

    public async Task RemoveTrack(Guid trackId)
    {
        await _playlistService.RemoveTrackFromLikedSongs(trackId);
    }

    public async Task RemoveArtist(Guid artistId)
    {
        await _context.FavoriteArtists.Where(t => t.ArtistId == artistId).ExecuteDeleteAsync();
        await _context.SaveChangesAsync();
    }

    public async Task<List<SimpleAlbumDto>> GetAllAlbums()
    {
        var albumIds = _context.FavoriteAlbums.Select(t => t.AlbumId).ToList();
        var albums = await _context
            .Albums
            .Where(c => albumIds.Contains(c.Id))
            .ProjectTo<SimpleAlbumDto>(_mapper.ConfigurationProvider)
            .ToListAsync();

        await _artworkMappingHelper.MapArtworksToAlbums(albums);
        return albums;
    }

    public async Task<PlaylistDto> GetAllTracks()
    {
        return await _playlistService.GetLikedSongsPlaylist();
    }

    public async Task<FavoritesSummaryDto> GetSummary()
    {
        var tracks = await _context.PlaylistTracks.CountAsync(pt => pt.Playlist.Type == PlaylistType.LikedSongs);
        var albums = await _context.FavoriteAlbums.CountAsync();
        var artists = await _context.FavoriteArtists.CountAsync();
        return new FavoritesSummaryDto(tracks, albums, artists);
    }
}
