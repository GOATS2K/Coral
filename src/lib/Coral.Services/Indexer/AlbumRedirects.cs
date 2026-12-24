using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <summary>
/// Old album ids after a join or a split (<see cref="AlbumRedirect"/>): apps keep album ids for their downloads and
/// saved albums, and an old id opens the album its tracks went to.
/// </summary>
public static class AlbumRedirects
{
    private const int MaxHops = 16;

    /// <summary>
    /// The album this id is now: itself when it exists, else the album its redirects lead to. Null when there is none.
    /// </summary>
    public static async Task<Guid?> Resolve(CoralDbContext context, Guid albumId, CancellationToken cancellationToken = default)
    {
        for (var hops = 0; hops < MaxHops; hops++)
        {
            if (await context.Albums.AnyAsync(a => a.Id == albumId, cancellationToken))
                return albumId;
            var next = await context.AlbumRedirects
                .Where(r => r.FromAlbumId == albumId)
                .Select(r => (Guid?)r.ToAlbumId)
                .FirstOrDefaultAsync(cancellationToken);
            if (next == null)
                return null;
            albumId = next.Value;
        }

        return null;
    }

    /// <summary>An album's own key, as the scan finds albums by it.</summary>
    public record Key(string Name, int? Year, int? DiscTotal, int? TrackTotal, string? GroupKey);

    /// <summary>
    /// The album <paramref name="from"/> is empty and goes: its id opens <paramref name="to"/>. Keeps its key, so an
    /// album made again with that key gets the id back, with its added date and its favourites. Before the empty
    /// album's favourites move and it is deleted.
    /// </summary>
    public static async Task Add(CoralDbContext context, Guid from, Guid to)
    {
        var album = await context.Albums.AsNoTracking()
            .Where(a => a.Id == from)
            .Select(a => new { a.Name, a.ReleaseYear, a.DiscTotal, a.TrackTotal, a.GroupKey, a.CreatedAt })
            .SingleOrDefaultAsync();
        if (album == null || from == to)
            return;
        await context.AlbumRedirects.Where(r => r.FromAlbumId == from).ExecuteDeleteAsync();
        context.AlbumRedirects.Add(new AlbumRedirect
        {
            FromAlbumId = from, ToAlbumId = to, Name = album.Name, ReleaseYear = album.ReleaseYear,
            DiscTotal = album.DiscTotal, TrackTotal = album.TrackTotal, GroupKey = album.GroupKey,
            CreatedAt = DateTime.UtcNow, AlbumAddedAt = album.CreatedAt,
            FavoritedBy = await context.FavoriteAlbums.IgnoreQueryFilters()
                .Where(f => f.AlbumId == from).Select(f => f.UserId).ToListAsync(),
        });
        await context.SaveChangesAsync();
    }

    /// <summary>An emptied album as its redirect keeps it, for an album made again with its key.</summary>
    /// <param name="ToAlbumId">The album most of its tracks went to.</param>
    public record OldAlbum(Guid Id, Guid ToAlbumId, DateTime? AddedAt, IReadOnlyList<Guid> FavoritedBy);

    /// <summary>The old albums that are albums again: a scan or a regroup gave their ids back and didn't finish.</summary>
    public static async Task<List<OldAlbum>> GivenBack(CoralDbContext context) =>
        (await context.AlbumRedirects.AsNoTracking()
            .Where(r => context.Albums.Any(a => a.Id == r.FromAlbumId))
            .ToListAsync())
        .Select(OldAlbumOf).ToList();

    private static OldAlbum OldAlbumOf(AlbumRedirect row) =>
        new(row.FromAlbumId, row.ToAlbumId, row.AlbumAddedAt, row.FavoritedBy ?? []);

    /// <summary>The old albums whose ids are free to be given back, by key: the oldest redirect of each key.</summary>
    public static async Task<Dictionary<Key, OldAlbum>> OldAlbums(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        var rows = await context.AlbumRedirects.AsNoTracking()
            .Where(r => !context.Albums.Any(a => a.Id == r.FromAlbumId))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.FromAlbumId)
            .ToListAsync(cancellationToken);
        var albums = new Dictionary<Key, OldAlbum>();
        foreach (var row in rows)
        {
            albums.TryAdd(new Key(row.Name, row.ReleaseYear, row.DiscTotal, row.TrackTotal, row.GroupKey), OldAlbumOf(row));
        }
        return albums;
    }

    /// <summary>
    /// Redirects of ids that are albums again (a scan gave them back): they lead nowhere now. Only of albums with tracks:
    /// a stopped scan leaves an emptied album beside its redirect, and the id needs it once that album is deleted.
    /// </summary>
    public static Task<int> DeleteGivenBack(CoralDbContext context) =>
        context.AlbumRedirects.Where(r => context.Tracks.Any(t => t.AlbumId == r.FromAlbumId)).ExecuteDeleteAsync();

    /// <summary>The id to answer with: the album it leads to, else the id as it was (so a 404 stays a 404).</summary>
    public static async Task<Guid> ResolveOrSame(CoralDbContext context, Guid albumId, CancellationToken cancellationToken = default) =>
        await Resolve(context, albumId, cancellationToken) ?? albumId;
}
