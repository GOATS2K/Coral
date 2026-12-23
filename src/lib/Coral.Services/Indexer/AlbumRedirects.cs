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

    /// <summary>The id to answer with: the album it leads to, else the id as it was (so a 404 stays a 404).</summary>
    public static async Task<Guid> ResolveOrSame(CoralDbContext context, Guid albumId, CancellationToken cancellationToken = default) =>
        await Resolve(context, albumId, cancellationToken) ?? albumId;
}
