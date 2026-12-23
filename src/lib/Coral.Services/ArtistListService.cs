using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Coral.Services.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

public interface IArtistListService
{
    /// <summary>A page of the library's artists, with release counts and artwork.</summary>
    /// <summary>
    /// A page of the library's artists, with release counts and artwork. <paramref name="search"/> keeps the artists
    /// whose name, or a spelling merged into them, contains it (ignoring case and accents).
    /// </summary>
    Task<PaginatedQuery<ArtistListItemDto>> GetArtists(int offset, int limit, ArtistSort sort, string? search = null);

    /// <summary>These artists as list items, in no particular order; unknown ids are left out.</summary>
    Task<List<ArtistListItemDto>> GetArtistsByIds(IReadOnlyCollection<Guid> ids);

    /// <summary>The favourite artists, by name, with release counts and artwork.</summary>
    Task<List<ArtistListItemDto>> GetFavoriteArtists();
}

public class ArtistListService : IArtistListService
{
    private readonly CoralDbContext _context;

    public ArtistListService(CoralDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// The artists a list shows: not "Various Artists", the compilations' stand-in (the user: "VA is not a valid
    /// artist"). Compilations stay under Albums and in each artist's Appears on.
    /// </summary>
    private IQueryable<Artist> Listed =>
        _context.Artists.Where(a => a.Name.ToLower() != VariousArtistsKey);

    private static readonly string VariousArtistsKey = AlbumIdentity.VariousArtists.ToLowerInvariant();

    public async Task<PaginatedQuery<ArtistListItemDto>> GetArtists(int offset, int limit, ArtistSort sort, string? search = null)
    {
        var listed = Listed;
        if (!string.IsNullOrWhiteSpace(search))
        {
            // SearchText holds the name and any merged-away spelling, lower case, with and without accents
            var term = search.Trim().ToLowerInvariant();
            listed = listed.Where(a => a.SearchText.Contains(term));
        }

        var total = await listed.CountAsync();
        var rows = Rows(listed);
        var ordered = sort switch
        {
            ArtistSort.Name => rows.OrderBy(r => r.Name).ThenBy(r => r.Id),
            ArtistSort.Releases => rows.OrderByDescending(r => r.ReleaseCount).ThenBy(r => r.Name).ThenBy(r => r.Id),
            _ => rows.OrderByDescending(r => r.Id),
        };
        var page = await ordered.Skip(offset).Take(limit).ToListAsync();
        var data = await ToDtos(page);

        return new PaginatedQuery<ArtistListItemDto>
        {
            AvailableRecords = Math.Max(0, total - (offset + limit)),
            ResultCount = data.Count,
            TotalRecords = total,
            Data = data,
        };
    }

    public async Task<List<ArtistListItemDto>> GetArtistsByIds(IReadOnlyCollection<Guid> ids)
    {
        var page = await Rows(_context.Artists.Where(a => ids.Contains(a.Id))).ToListAsync();
        return await ToDtos(page);
    }

    public async Task<List<ArtistListItemDto>> GetFavoriteArtists()
    {
        var page = await Rows(Listed.Where(a => a.Favorites.Any()))
            .OrderBy(r => r.Name)
            .ToListAsync();
        return await ToDtos(page);
    }

    /// <summary>Release count: distinct albums over all the artist's roles. Artwork: the newest of those albums
    /// (release year, then the full date, then when it was added) that has artwork.</summary>
    private static IQueryable<Row> Rows(IQueryable<Artist> artists) =>
        artists.Select(a => new Row
        {
            Id = a.Id,
            Name = a.Name,
            Favorited = a.Favorites.Any(),
            ReleaseCount = a.Roles.SelectMany(r => r.Albums).Select(al => al.Id).Distinct().Count(),
            ArtworkId = a.Roles.SelectMany(r => r.Albums)
                .Where(al => al.Artwork != null)
                // By the date's year: a date that can't exist leaves ReleaseYear empty, and the date has the year
                .OrderByDescending(al => al.ReleaseDate != null ? al.ReleaseDate.Substring(0, 4) : al.ReleaseYear.ToString())
                .ThenByDescending(al => al.ReleaseDate!.Length)
                .ThenByDescending(al => al.ReleaseDate)
                .ThenByDescending(al => al.CreatedAt)
                .Select(al => (Guid?)al.Artwork!.Id)
                .FirstOrDefault(),
        });

    private class Row
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = null!;
        public bool Favorited { get; init; }
        public int ReleaseCount { get; init; }
        public Guid? ArtworkId { get; init; }
    }

    private async Task<List<ArtistListItemDto>> ToDtos(List<Row> rows)
    {
        var artworkIds = rows.Where(r => r.ArtworkId != null).Select(r => r.ArtworkId!.Value).Distinct().ToList();
        var artworks = (await _context.Artworks.AsNoTracking().Where(a => artworkIds.Contains(a.Id)).ToListAsync())
            .ToDictionary(a => a.Id, a => DtoMapper.ToArtworkDto(a));
        return rows.Select(r => new ArtistListItemDto
        {
            Id = r.Id,
            Name = r.Name,
            Favorited = r.Favorited,
            ReleaseCount = r.ReleaseCount,
            Artwork = r.ArtworkId is { } id ? artworks.GetValueOrDefault(id) : null,
        }).ToList();
    }
}
