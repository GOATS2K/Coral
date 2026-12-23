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
    /// album made again with that key gets the id back. Before the empty album is deleted.
    /// </summary>
    public static async Task Add(CoralDbContext context, Guid from, Guid to)
    {
        var album = await context.Albums.AsNoTracking()
            .Where(a => a.Id == from)
            .Select(a => new { a.Name, a.ReleaseYear, a.DiscTotal, a.TrackTotal, a.GroupKey })
            .SingleOrDefaultAsync();
        if (album == null || from == to)
            return;
        await context.AlbumRedirects.Where(r => r.FromAlbumId == from).ExecuteDeleteAsync();
        context.AlbumRedirects.Add(new AlbumRedirect
        {
            FromAlbumId = from, ToAlbumId = to, Name = album.Name, ReleaseYear = album.ReleaseYear,
            DiscTotal = album.DiscTotal, TrackTotal = album.TrackTotal, GroupKey = album.GroupKey,
            CreatedAt = DateTime.UtcNow,
        });
        await context.SaveChangesAsync();
    }

    /// <summary>The old ids that are free to be given back, by key: the oldest redirect of each key.</summary>
    public static async Task<Dictionary<Key, Guid>> OldIds(CoralDbContext context, CancellationToken cancellationToken = default)
    {
        var rows = await context.AlbumRedirects.AsNoTracking()
            .Where(r => !context.Albums.Any(a => a.Id == r.FromAlbumId))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.FromAlbumId)
            .Select(r => new { r.FromAlbumId, Key = new Key(r.Name, r.ReleaseYear, r.DiscTotal, r.TrackTotal, r.GroupKey) })
            .ToListAsync(cancellationToken);
        var ids = new Dictionary<Key, Guid>();
        foreach (var row in rows)
            ids.TryAdd(row.Key, row.FromAlbumId);
        return ids;
    }

    /// <summary>Redirects of ids that are albums again (a scan gave them back): they lead nowhere now.</summary>
    public static Task<int> DeleteGivenBack(CoralDbContext context) =>
        context.AlbumRedirects.Where(r => context.Albums.Any(a => a.Id == r.FromAlbumId)).ExecuteDeleteAsync();

    /// <summary>The id to answer with: the album it leads to, else the id as it was (so a 404 stays a 404).</summary>
    public static async Task<Guid> ResolveOrSame(CoralDbContext context, Guid albumId, CancellationToken cancellationToken = default) =>
        await Resolve(context, albumId, cancellationToken) ?? albumId;
}
