using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Sharing;

/// <summary>
/// The shared album and its cover, as a visitor sees them. The audio: <see cref="SharedAudio"/>. No query depends on who
/// is signed in.
/// </summary>
public class SharedAlbumService(CoralDbContext context, ILibraryService library)
{
    /// <summary>Null while the album isn't in the library.</summary>
    public async Task<SharedAlbumDto?> Album(SharedLink link)
    {
        // An id without an album can lead to another one (AlbumRedirects), which this link does not open
        if (await library.GetAlbum(link.AlbumId) is not { } album || album.Id != link.AlbumId || album.Tracks.Count == 0)
            return null;
        return new SharedAlbumDto
        {
            Name = album.Name,
            Artists = album.Artists.Select(a => a.Name).ToList(),
            Type = album.Type,
            ReleaseYear = album.ReleaseYear,
            ReleaseDate = album.ReleaseDate,
            Artworks = await Artworks(link),
            Downloads = link.Downloads,
            Tracks = album.Tracks.Select(t => new SharedTrackDto
            {
                Key = SharedKeys.Of(link.Token, t.Id),
                Title = t.Title,
                DurationInSeconds = t.DurationInSeconds,
                TrackNumber = t.TrackNumber,
                DiscNumber = t.DiscNumber,
                Artists = t.Artists.Select(a => new SharedArtistDto(a.Name, a.Role)).ToList(),
                Genre = t.Genre?.Name,
                Format = SharedAudio.FormatFor(link, t.Format),
            }).ToList(),
        };
    }

    private Task<Artwork?> ArtworkOf(SharedLink link) =>
        context.Artworks.AsNoTracking().FirstOrDefaultAsync(a => a.AlbumId == link.AlbumId);

    /// <summary>The cover's addresses in this link. They change with the cover, so an open page shows the new one.</summary>
    private async Task<ArtworkDto?> Artworks(SharedLink link)
    {
        if (await ArtworkOf(link) is not { } artwork)
            return null;
        string Url(ArtworkSize size) => string.IsNullOrEmpty(artwork.GetPath(size))
            ? ""
            : $"/api/shared/{link.Token}/cover?size={size}&v={SharedKeys.Of(link.Token, artwork.Id):N}";
        return new ArtworkDto
        {
            Small = Url(ArtworkSize.Small), Medium = Url(ArtworkSize.Medium), Original = Url(ArtworkSize.Original), Colors = artwork.Colors,
        };
    }

    public async Task<string?> CoverPath(SharedLink link, ArtworkSize size) => (await ArtworkOf(link))?.GetPath(size);
}
