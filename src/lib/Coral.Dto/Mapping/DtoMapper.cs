using Coral.Database.Models;
using Coral.Dto.Auth;
using Coral.Dto.Models;
using Riok.Mapperly.Abstractions;

namespace Coral.Dto.Mapping;

/// <summary>
/// Entity → DTO mappings, generated at compile time by Mapperly. The <c>ProjectTo…</c> methods build EF Core queries
/// (only the DTO's columns are read); the <c>To…</c> methods map loaded entities.
/// Every DTO member is mapped or ignored here explicitly: an unmapped one fails the build (RMG012).
/// </summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
public static partial class DtoMapper
{
    // ---- query projections ----

    public static partial IQueryable<SimpleAlbumDto> ProjectToSimpleAlbumDto(this IQueryable<Album> q);
    public static partial IQueryable<AlbumDto> ProjectToAlbumDto(this IQueryable<Album> q);
    public static partial IQueryable<TrackDto> ProjectToTrackDto(this IQueryable<Track> q);
    public static partial IQueryable<SimpleTrackDto> ProjectToSimpleTrackDto(this IQueryable<Track> q);
    public static partial IQueryable<SimpleArtistDto> ProjectToSimpleArtistDto(this IQueryable<Artist> q);
    public static partial IQueryable<MusicLibraryDto> ProjectToMusicLibraryDto(this IQueryable<MusicLibrary> q);
    public static partial IQueryable<PlaylistSummaryDto> ProjectToPlaylistSummaryDto(this IQueryable<Playlist> q);
    public static partial IQueryable<PlaylistDto> ProjectToPlaylistDto(this IQueryable<Playlist> q);
    public static partial IQueryable<PlaylistTrackDto> ProjectToPlaylistTrackDto(this IQueryable<PlaylistTrack> q);

    // ---- albums ----

    // Artworks, label, catalogue number and genres are mapped after the query (AlbumMappingHelper), and the modified date
    // in LibraryService.SetModified: artworks are a
    // JSON column, and labels and genres go by their merged names. Main artists in credit order.
    [MapPropertyFromSource(nameof(SimpleAlbumDto.Artists), Use = nameof(MainArtists))]
    [MapPropertyFromSource(nameof(SimpleAlbumDto.Favorited), Use = nameof(IsFavorite))]
    [MapPropertyFromSource(nameof(SimpleAlbumDto.TrackCount), Use = nameof(AlbumTrackCount))]
    [MapPropertyFromSource(nameof(SimpleAlbumDto.DiscCount), Use = nameof(AlbumDiscCount))]
    [MapperIgnoreTarget(nameof(SimpleAlbumDto.Artworks))]
    [MapperIgnoreTarget(nameof(SimpleAlbumDto.ModifiedAt))]
    [MapperIgnoreTarget(nameof(SimpleAlbumDto.Label))]
    [MapperIgnoreTarget(nameof(SimpleAlbumDto.CatalogNumber))]
    [MapperIgnoreTarget(nameof(SimpleAlbumDto.Genres))]
    public static partial SimpleAlbumDto ToSimpleAlbumDto(Album album);

    // In a query a COUNT: a null test here made EF load every column of every track beside it
    private static int AlbumTrackCount(Album album) => album.Tracks.Count;
    private static int AlbumDiscCount(Album album) => album.Tracks.Select(t => t.DiscNumber > 1 ? t.DiscNumber : 1).Distinct().Count();

    [IncludeMappingConfiguration(nameof(ToSimpleAlbumDto))]
    public static partial AlbumDto ToAlbumDto(Album album);

    public static partial SimpleTrackAlbumDto ToSimpleTrackAlbumDto(Album album);

    private static IEnumerable<SimpleArtistDto> MainArtists(Album album) => album.ArtistLinks
        .Where(l => l.ArtistWithRole.Role == ArtistRole.Main)
        .OrderBy(l => l.AppearanceOrder)
        .Select(l => ToSimpleArtistDto(l.ArtistWithRole));

    // The signed-in user's: CoralDbContext filters favourites to them
    private static bool IsFavorite(Album album) => album.Favorites.Any();

    // ---- artists ----

    [MapProperty(nameof(ArtistWithRole.ArtistId), nameof(SimpleArtistDto.Id))]
    [MapProperty(new[] { nameof(ArtistWithRole.Artist), nameof(Artist.Name) }, nameof(SimpleArtistDto.Name))]
    [MapperIgnoreTarget(nameof(SimpleArtistDto.Favorited))]
    public static partial SimpleArtistDto ToSimpleArtistDto(ArtistWithRole artist);

    [MapProperty(nameof(ArtistWithRole.ArtistId), nameof(ArtistWithRoleDto.Id))]
    [MapProperty(new[] { nameof(ArtistWithRole.Artist), nameof(Artist.Name) }, nameof(ArtistWithRoleDto.Name))]
    [MapperIgnoreTarget(nameof(ArtistWithRoleDto.Favorited))]
    public static partial ArtistWithRoleDto ToArtistWithRoleDto(ArtistWithRole artist);

    [MapPropertyFromSource(nameof(SimpleArtistDto.Favorited), Use = nameof(IsFavoriteArtist))]
    public static partial SimpleArtistDto ToSimpleArtistDto(Artist artist);

    private static bool IsFavoriteArtist(Artist artist) => artist.Favorites.Any();

    // ---- tracks ----

    // Credits and genres in the order they appear in the tags; Favorited is filled after the query
    [MapPropertyFromSource(nameof(TrackDto.Artists), Use = nameof(TrackArtists))]
    [MapPropertyFromSource(nameof(TrackDto.Genres), Use = nameof(TrackGenres))]
    [MapPropertyFromSource(nameof(TrackDto.Format), Use = nameof(TrackFormat))]
    [MapPropertyFromSource(nameof(TrackDto.Key), Use = nameof(TrackKey))]
    [MapPropertyFromSource(nameof(TrackDto.Mood), Use = nameof(TrackMood))]
    [MapperIgnoreTarget(nameof(TrackDto.Favorited))]
    public static partial TrackDto ToTrackDto(Track track);

    [MapPropertyFromSource(nameof(SimpleTrackDto.Artists), Use = nameof(TrackArtists))]
    [MapPropertyFromSource(nameof(SimpleTrackDto.Genres), Use = nameof(TrackGenres))]
    [MapPropertyFromSource(nameof(SimpleTrackDto.Format), Use = nameof(TrackFormat))]
    [MapPropertyFromSource(nameof(SimpleTrackDto.Key), Use = nameof(TrackKey))]
    [MapPropertyFromSource(nameof(SimpleTrackDto.Mood), Use = nameof(TrackMood))]
    [MapperIgnoreTarget(nameof(SimpleTrackDto.Favorited))]
    public static partial SimpleTrackDto ToSimpleTrackDto(Track track);

    public static partial GenreDto ToGenreDto(Genre genre);

    private static List<ArtistWithRoleDto> TrackArtists(Track track) => track.ArtistLinks
        .OrderBy(l => l.AppearanceOrder)
        .Select(l => ToArtistWithRoleDto(l.ArtistWithRole))
        .ToList();

    private static List<GenreDto> TrackGenres(Track track) => track.GenreLinks
        .OrderBy(l => l.AppearanceOrder)
        .Select(l => ToGenreDto(l.Genre))
        .ToList();

    private static AudioFormatDto TrackFormat(Track track) => new AudioFormatDto
    {
        Codec = track.AudioFile.Codec,
        BitDepth = track.AudioFile.AudioMetadata.BitDepth,
        SampleRate = (int)track.AudioFile.AudioMetadata.SampleRate,
        Bitrate = track.AudioFile.AudioMetadata.Bitrate,
        Channels = track.AudioFile.AudioMetadata.Channels,
    };

    // Read from the track's own columns in the same query; the name comes from the key table after the query
    private static TrackKeyDto? TrackKey(Track track) => track.MusicalKey == null || track.MusicalKeySource == null
        ? null
        : new TrackKeyDto
        {
            Camelot = track.MusicalKey,
            Name = MusicalKeyNames.Name(track.MusicalKey),
            Source = track.MusicalKeySource.Value,
        };

    private static TrackMoodDto? TrackMood(Track track) =>
        track.MoodAggressive == null || track.MoodRelaxed == null || track.MoodHappy == null
            ? null
            : new TrackMoodDto
            {
                Aggressive = track.MoodAggressive.Value,
                Relaxed = track.MoodRelaxed.Value,
                Happy = track.MoodHappy.Value,
            };

    // ---- playlists ----

    // Artworks are filled after the query
    [MapPropertyFromSource(nameof(PlaylistSummaryDto.TrackCount), Use = nameof(TrackCount))]
    [MapPropertyFromSource(nameof(PlaylistSummaryDto.DurationInSeconds), Use = nameof(Duration))]
    [MapperIgnoreTarget(nameof(PlaylistSummaryDto.Artworks))]
    public static partial PlaylistSummaryDto ToPlaylistSummaryDto(Playlist playlist);

    [IncludeMappingConfiguration(nameof(ToPlaylistSummaryDto))]
    [MapPropertyFromSource(nameof(PlaylistDto.Tracks), Use = nameof(PlaylistTracks))]
    [MapperIgnoreTarget(nameof(PlaylistDto.Gone))] // Filled after the query
    public static partial PlaylistDto ToPlaylistDto(Playlist playlist);

    [MapProperty(nameof(PlaylistTrack.CreatedAt), nameof(PlaylistTrackDto.AddedAt))]
    [MapperIgnoreTarget(nameof(PlaylistTrackDto.Artworks))]
    public static partial PlaylistTrackDto ToPlaylistTrackDto(PlaylistTrack playlistTrack);

    // Reads through Track, so entries whose track is gone aren't counted
    private static int TrackCount(Playlist playlist) => playlist.Tracks.Count(t => t.Track.DurationInSeconds >= 0);

    private static int Duration(Playlist playlist) => playlist.Tracks.Sum(t => t.Track.DurationInSeconds);

    private static List<PlaylistTrackDto> PlaylistTracks(Playlist playlist) => playlist.Tracks
        .OrderBy(t => t.Position)
        .Select(t => ToPlaylistTrackDto(t))
        .ToList();

    // ---- libraries, users, devices, artwork ----

    public static partial MusicLibraryDto ToMusicLibraryDto(MusicLibrary library);

    public static partial UserDto ToUserDto(User user);

    public static partial List<UserDto> ToUserDtos(IEnumerable<User> users);

    // IsCurrent is set by the device service
    [MapPropertyFromSource(nameof(DeviceDto.Name), Use = nameof(DeviceName))]
    [MapPropertyFromSource(nameof(DeviceDto.HasActiveSession), Use = nameof(HasActiveSession))]
    [MapperIgnoreTarget(nameof(DeviceDto.IsCurrent))]
    public static partial DeviceDto ToDeviceDto(Device device);

    private static string DeviceName(Device device) => device.CustomName ?? device.Name;

    private static bool HasActiveSession(Device device) => device.TokenId != null;

    /// <summary>The artwork's URLs per size, "" for a size it doesn't have.</summary>
    public static ArtworkDto ToArtworkDto(Artwork artwork) => new()
    {
        Small = ArtworkUrl(artwork.Id, ArtworkSize.Small, artwork.GetPath(ArtworkSize.Small)),
        Medium = ArtworkUrl(artwork.Id, ArtworkSize.Medium, artwork.GetPath(ArtworkSize.Medium)),
        Original = ArtworkUrl(artwork.Id, ArtworkSize.Original, artwork.GetPath(ArtworkSize.Original)),
        Colors = artwork.Colors,
    };

    private static string ArtworkUrl(Guid artworkId, ArtworkSize size, string? path) =>
        string.IsNullOrEmpty(path) ? "" : $"/api/artwork/{artworkId}?size={size}";
}
