using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>
/// Covers chosen in Coral: a <see cref="TagOverride"/> row per track with the key <see cref="TagKeys.Cover"/>. Its value
/// is the album it was chosen for and the picture's name in <see cref="CoverStore"/> ("album:hash.jpg"), with no name for
/// "removed". A row for the album its track is on decides: a scan leaves that album's cover alone.
/// </summary>
public static class CoverRows
{
    public static string Value(Guid albumId, string? picture) => $"{albumId}:{picture}";

    /// <summary>The picture's name in a row's value, or null for "removed".</summary>
    public static string? Picture(string value) => value[(value.IndexOf(':') + 1)..] is { Length: > 0 } name ? name : null;

    /// <summary>Whether the album's cover was chosen in Coral.</summary>
    public static Task<bool> Decide(CoralDbContext context, Guid albumId)
    {
        var chosen = Value(albumId, null);
        return context.TagOverrides.AnyAsync(o => o.Key == TagKeys.Cover && o.Track.AlbumId == albumId && o.Value!.StartsWith(chosen));
    }

    /// <summary>The cover chosen for the album shows again, after its rows came back (TrackMemory).</summary>
    public static async Task Show(CoralDbContext context, IArtworkService artwork, Guid albumId)
    {
        var chosen = Value(albumId, null);
        var value = await context.TagOverrides.Where(o => o.Key == TagKeys.Cover && o.Track.AlbumId == albumId && o.Value!.StartsWith(chosen))
            .OrderByDescending(o => o.UpdatedAt).Select(o => o.Value).FirstOrDefaultAsync();
        if (value == null) return;
        var path = Picture(value) is { } picture ? CoverStore.PathOf(picture) : null;
        if (path == null || File.Exists(path)) await artwork.Show(albumId, path);
    }

    /// <summary>
    /// After a scan: an album that got a new id (its tags changed) keeps its cover. When more than half of its tracks
    /// have the same row for another album, the rows are for this album from now on. One track that moved to another
    /// album doesn't bring its cover. An album that was empty for a while gets its own cover back.
    /// </summary>
    public static async Task Follow(CoralDbContext context, IArtworkService artwork, Guid libraryId)
    {
        var rows = await context.TagOverrides.AsNoTracking()
            .Where(o => o.Key == TagKeys.Cover && o.Track.AudioFile.LibraryId == libraryId)
            .Select(o => new { o.Id, o.Track.AlbumId, Value = o.Value!, o.UpdatedAt, HasArtwork = o.Track.Album.Artwork != null, o.Track.Album.GroupKey }).ToListAsync();
        foreach (var album in rows.GroupBy(r => r.AlbumId))
        {
            var chosen = album.Where(r => r.Value.StartsWith(Value(album.Key, null))).MaxBy(r => r.UpdatedAt);
            if (chosen != null && chosen.HasArtwork == (Picture(chosen.Value) != null))
                continue;
            // An Unknown Album holds files of many folders: it takes no folder's cover, which finds its folder again
            if (chosen == null && Indexer.UnknownAlbum.Is(album.First().GroupKey))
                continue;
            var same = album.GroupBy(r => r.Value).MaxBy(g => g.Count())!;
            if (chosen == null && same.Count() * 2 <= await context.Tracks.CountAsync(t => t.AlbumId == album.Key))
                continue;
            var picture = Picture(chosen?.Value ?? same.Key);
            var path = picture == null ? null : CoverStore.PathOf(picture);
            if (path != null && !File.Exists(path))
                continue;
            await artwork.Show(album.Key, path);
            if (chosen != null)
                continue;
            var ids = same.Select(r => r.Id).ToList();
            var value = Value(album.Key, picture);
            await context.TagOverrides.Where(o => ids.Contains(o.Id)).ExecuteUpdateAsync(set => set.SetProperty(o => o.Value, value));
        }
    }
}
