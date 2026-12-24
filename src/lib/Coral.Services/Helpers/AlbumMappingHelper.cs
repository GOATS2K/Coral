using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Helpers;

public interface IAlbumMappingHelper
{
    /// <summary>
    /// Fills what an album query can't: the artwork (a JSON column), and the label, catalogue number and genres by
    /// their merged names (<see cref="MergedNames"/>).
    /// </summary>
    Task MapAlbums<T>(IEnumerable<T> albums) where T : SimpleAlbumDto;
    Task MapAlbums<T>(params T[] albums) where T : SimpleAlbumDto;
}

/// <param name="names">The server's one cache of the merged names (a singleton); null: read them each time.</param>
public class AlbumMappingHelper(CoralDbContext context, MergedNamesCache? names = null) : IAlbumMappingHelper
{
    /// <summary>From this many albums on (the whole list), the queries read every row and leave out the rest here.</summary>
    private const int ManyAlbums = 1000;

    private sealed record AlbumRelease(Guid Id, Guid? LabelId, string? CatalogNumber);

    private sealed record AlbumGenre(Guid AlbumId, Guid TrackId, Guid GenreId);

    /// <summary>A track and one of its merged genres.</summary>
    private sealed record TrackMergedGenre(Guid TrackId, Guid GenreId);

    public async Task MapAlbums<T>(IEnumerable<T> albums) where T : SimpleAlbumDto
    {
        var albumList = albums.ToList();
        if (albumList.Count == 0) return;

        var albumIds = albumList.Select(a => a.Id).Distinct().ToList();
        var all = albumIds.Count >= ManyAlbums;
        var artworks = await context.Artworks.AsNoTracking()
            .Where(a => all || albumIds.Contains(a.AlbumId))
            .ToListAsync();
        var artworkByAlbum = artworks.ToDictionary(a => a.AlbumId);

        var releases = await context.Albums.AsNoTracking()
            .Where(a => all || albumIds.Contains(a.Id))
            .Select(a => new AlbumRelease(a.Id, a.LabelId, a.CatalogNumber))
            .ToDictionaryAsync(a => a.Id);

        var genreRows = await context.Set<TrackGenre>().AsNoTracking()
            .Where(l => all || albumIds.Contains(l.Track.AlbumId))
            .Select(l => new AlbumGenre(l.Track.AlbumId, l.TrackId, l.GenreId))
            .ToListAsync();
        var merged = names != null
            ? await names.Get(context, genreRows.Select(r => r.GenreId).Distinct(),
                releases.Values.Where(r => r.LabelId != null).Select(r => r.LabelId!.Value).Distinct())
            : await MergedNames.Load(context);
        var genresByAlbum = genreRows
            .GroupBy(r => r.AlbumId)
            .ToDictionary(g => g.Key, g => AlbumGenres(g, merged));

        foreach (var album in albumList)
        {
            if (artworkByAlbum.TryGetValue(album.Id, out var artwork))
                album.Artworks = DtoMapper.ToArtworkDto(artwork);
            if (releases.TryGetValue(album.Id, out var release))
            {
                album.Label = release.LabelId is { } labelId ? merged.Labels.GetValueOrDefault(labelId) : null;
                // The database has empty strings: an empty number is none
                album.CatalogNumber = string.IsNullOrWhiteSpace(release.CatalogNumber) ? null : release.CatalogNumber;
            }
            album.Genres = genresByAlbum.GetValueOrDefault(album.Id) ?? [];
        }
    }

    /// <summary>
    /// The album's genres by their merged names, the one most of its tracks have first, ties by name. A track counts
    /// once for each merged genre, also when its tag lists two of its spellings.
    /// </summary>
    private static List<GenreDto> AlbumGenres(IEnumerable<AlbumGenre> rows, MergedNames merged) => rows
        .Where(r => merged.Genres.ContainsKey(r.GenreId))
        .Select(r => new TrackMergedGenre(r.TrackId, merged.Genres[r.GenreId].Id))
        .Distinct()
        .GroupBy(r => r.GenreId)
        // A merged genre's id is one of its spellings' ids
        .Select(g => new { Genre = merged.Genres[g.Key], Tracks = g.Count() })
        .OrderByDescending(g => g.Tracks)
        .ThenBy(g => g.Genre.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(g => g.Genre.Name, StringComparer.Ordinal)
        .Select(g => g.Genre)
        .ToList();

    public Task MapAlbums<T>(params T[] albums) where T : SimpleAlbumDto
    {
        return MapAlbums((IEnumerable<T>)albums);
    }
}
