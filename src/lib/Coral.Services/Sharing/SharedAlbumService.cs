using System.IO.Compression;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Mapping;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Sharing;

/// <param name="Path">The stored file.</param>
/// <param name="Name">Its name in a download. In the zip of an album with discs, with the disc's folder.</param>
public record SharedFile(string Path, string Name);

/// <summary>
/// What a link gives a visitor. Everything is looked up in the link's album, so nothing else can be asked for, and no
/// query depends on who is signed in.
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
                Format = t.Format,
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

    /// <summary>The track with this key, with its file. Null: this link has no such track.</summary>
    public async Task<Track?> Track(SharedLink link, Guid key)
    {
        var ids = await context.Tracks.Where(t => t.AlbumId == link.AlbumId).Select(t => t.Id).ToListAsync();
        var id = ids.FirstOrDefault(id => SharedKeys.Of(link.Token, id) == key);
        return id == Guid.Empty ? null : await library.GetTrack(id);
    }

    /// <summary>The album's stored files for its zip, in album order. No two have the same name.</summary>
    public async Task<List<SharedFile>> Files(SharedLink link)
    {
        var tracks = await context.Tracks.Where(t => t.AlbumId == link.AlbumId).OrderBy(t => t.SortIndex)
            .Select(t => new { t.DiscNumber, t.AudioFile.FilePath }).ToListAsync();
        var discs = tracks.Select(t => Math.Max(t.DiscNumber ?? 1, 1)).Distinct().Count() > 1;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return tracks.Select(t =>
        {
            var folder = discs ? $"Disc {Math.Max(t.DiscNumber ?? 1, 1)}/" : "";
            var name = folder + Path.GetFileName(t.FilePath);
            for (var n = 2; !names.Add(name); n++)
                name = $"{folder}{Path.GetFileNameWithoutExtension(t.FilePath)} ({n}){Path.GetExtension(t.FilePath)}";
            return new SharedFile(t.FilePath, name);
        }).ToList();
    }

    public Task<string> AlbumName(SharedLink link) => context.Albums.Where(a => a.Id == link.AlbumId).Select(a => a.Name).SingleAsync();

    /// <summary>Writes the zip as it is sent. Audio doesn't get smaller, so it isn't compressed.</summary>
    public static async Task WriteZip(IReadOnlyList<SharedFile> files, Stream output, CancellationToken cancellationToken)
    {
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);
        foreach (var file in files)
        {
            await using var source = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
            await using var entry = await zip.CreateEntry(file.Name, CompressionLevel.NoCompression).OpenAsync(cancellationToken);
            await source.CopyToAsync(entry, cancellationToken);
        }
    }
}
