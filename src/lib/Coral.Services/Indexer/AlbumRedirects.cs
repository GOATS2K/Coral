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
    /// <param name="trackIds">The tracks that left it, for <see cref="FollowTracks"/>. Null or empty: not known.</param>
    public static async Task Add(CoralDbContext context, Guid from, Guid to, List<Guid>? trackIds = null)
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
            TrackIds = trackIds is { Count: > 0 } ? trackIds : null,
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
        // Those that left with their music folder come first: their files are back
        var albums = (await context.RememberedAlbums.AsNoTracking().Where(r => !context.Albums.Any(a => a.Id == r.Id))
                .OrderByDescending(r => r.UpdatedAt).ToListAsync(cancellationToken))
            .DistinctBy(r => new Key(r.Name, r.ReleaseYear, r.DiscTotal, r.TrackTotal, r.GroupKey))
            .ToDictionary(r => new Key(r.Name, r.ReleaseYear, r.DiscTotal, r.TrackTotal, r.GroupKey), r => new OldAlbum(r.Id, r.Id, r.CreatedAt, []));
        foreach (var row in rows)
        {
            albums.TryAdd(new Key(row.Name, row.ReleaseYear, row.DiscTotal, row.TrackTotal, row.GroupKey), OldAlbumOf(row));
        }
        return albums;
    }

    /// <summary>An old album whose tracks left the album its id opened.</summary>
    /// <param name="FromAlbumId">The album they left.</param>
    /// <param name="ToAlbumId">The album most of them are on now. The old id opens it.</param>
    /// <param name="FavoritedBy">Whose favourite the old album was, when they came out of an Unknown Album.</param>
    public record NewHome(Guid FromAlbumId, Guid ToAlbumId, IReadOnlyList<Guid> FavoritedBy);

    private record TrackAlbum(Guid AlbumId, bool Unknown);

    /// <summary>
    /// An old id opens an album that has some of its own tracks. When none is left there, the id opens the album most
    /// of them are on now. Without this it would go on to where that album's other tracks went, to an album it never
    /// had to do with. An old id whose tracks are gone opens nothing once its album goes too. Before the emptied albums are
    /// deleted.
    /// </summary>
    public static async Task<List<NewHome>> FollowTracks(CoralDbContext context)
    {
        var rows = await context.AlbumRedirects.AsNoTracking()
            .Where(r => r.TrackIds != null && !context.Tracks.Any(t => t.AlbumId == r.FromAlbumId))
            .ToListAsync();
        var trackIds = rows.SelectMany(r => r.TrackIds!).Distinct().ToList();
        var albumOf = await context.Tracks.AsNoTracking().Where(t => trackIds.Contains(t.Id))
            .Select(t => new { t.Id, t.AlbumId, Unknown = t.Album.GroupKey != null && t.Album.GroupKey.StartsWith(UnknownAlbum.KeyPrefix) })
            .ToDictionaryAsync(t => t.Id, t => new TrackAlbum(t.AlbumId, t.Unknown));

        var homes = new List<NewHome>();
        foreach (var row in rows)
        {
            var albums = row.TrackIds!.Where(albumOf.ContainsKey).Select(id => albumOf[id]).ToList();
            if (albums.Any(a => a.AlbumId == row.ToAlbumId))
                continue;
            if (albums.Count == 0)
            {
                if (!await context.Tracks.AnyAsync(t => t.AlbumId == row.ToAlbumId))
                    await context.AlbumRedirects.Where(r => r.FromAlbumId == row.FromAlbumId).ExecuteDeleteAsync();
                continue;
            }
            var from = await Resolve(context, row.ToAlbumId);
            // The album it opened joined another one, with its tracks
            var to = albums.FirstOrDefault(a => a.AlbumId == from)
                     ?? albums.GroupBy(a => a).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.AlbumId).First().Key;
            var cameBack = !to.Unknown && row.FavoritedBy is { Count: > 0 }
                           && await context.Albums.AnyAsync(a => a.Id == from && a.GroupKey != null && a.GroupKey.StartsWith(UnknownAlbum.KeyPrefix));
            var redirect = context.AlbumRedirects.Where(r => r.FromAlbumId == row.FromAlbumId);
            await redirect.ExecuteUpdateAsync(set => set.SetProperty(r => r.ToAlbumId, to.AlbumId));
            // Its favourites go back once: from then on they are the new album's
            if (cameBack)
                await redirect.ExecuteUpdateAsync(set => set.SetProperty(r => r.FavoritedBy, (List<Guid>?)null));
            homes.Add(new NewHome(from ?? row.ToAlbumId, to.AlbumId, cameBack ? row.FavoritedBy! : []));
        }
        return homes;
    }

    /// <summary>
    /// For each track that left an album with a name for an Unknown Album: when the album it was on last was added.
    /// </summary>
    public static async Task<Dictionary<Guid, DateTime>> DatesBeforeUnknown(CoralDbContext context)
    {
        var rows = await context.AlbumRedirects.AsNoTracking()
            .Where(r => r.TrackIds != null && r.AlbumAddedAt != null
                        && !(r.GroupKey != null && r.GroupKey.StartsWith(UnknownAlbum.KeyPrefix)))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.FromAlbumId)
            .Select(r => new { r.TrackIds, r.AlbumAddedAt })
            .ToListAsync();
        var dates = new Dictionary<Guid, DateTime>();
        foreach (var row in rows)
            foreach (var track in row.TrackIds!)
                dates[track] = row.AlbumAddedAt!.Value;
        return dates;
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
