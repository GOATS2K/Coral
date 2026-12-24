using Coral.Database.Models;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Indexer;

/// <param name="AlbumsWithoutName">The folder's choice now.</param>
/// <param name="Albums">The albums its tracks are on now.</param>
/// <param name="AlbumsWithOtherChoice">How many there would be with the other choice. Null: Coral can't open a file it
/// has to read for this.</param>
public record AlbumCounts(AlbumsWithoutName AlbumsWithoutName, int Albums, int? AlbumsWithOtherChoice);

/// <summary>What the other choice for albums without a name would give, before anything changes.</summary>
public partial class IndexerService
{
    public async Task<AlbumCounts?> CountAlbums(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var library = await _context.MusicLibraries.AsNoTracking().SingleOrDefaultAsync(l => l.Id == libraryId, cancellationToken);
        if (library == null || library.LastScan == default)
            return null;
        _albumsWithoutName = library.AlbumsWithoutName == AlbumsWithoutName.UnknownAlbum
            ? AlbumsWithoutName.FolderName
            : AlbumsWithoutName.UnknownAlbum;
        _nameRules = await ArtistNameRules.Load(_context, cancellationToken);
        _readTagged.Clear();

        var stored = await StoredFolders(cancellationToken);
        var staying = stored.SelectMany(folder => folder).Where(f => f.LibraryId == libraryId).ToDictionary(f => f.TrackId);
        var now = staying.Values.Select(f => f.AlbumId).Distinct().Count();
        var others = new HashSet<AlbumRedirects.Key>();
        foreach (var folder in LooseFolders(stored, libraryId))
        {
            if (await GroupForCount(folder, cancellationToken) is not { } grouped)
                return new AlbumCounts(library.AlbumsWithoutName, now, null);
            if (grouped.Grouping is not { } grouping)
                continue;
            others.UnionWith(grouping.Tracks.Select(t => AlbumKeyOf(grouping.FolderIsAlbum ? grouping.Tracks[0] : t)));
            var moving = grouping.Tracks.Select(t => t.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var file in folder.Loose.Where(f => moving.Contains(f.Path)))
                staying.Remove(file.TrackId);
        }
        var stay = staying.Values.DistinctBy(f => f.AlbumId).ToList();
        others.ExceptWith(stay.Select(f => new AlbumRedirects.Key(f.AlbumName, f.Year, f.DiscTotal, f.TrackTotal, f.GroupKey)));
        return new AlbumCounts(library.AlbumsWithoutName, now, stay.Count + others.Count);
    }

    private record FolderForCount(FolderGrouping? Grouping);

    /// <summary>
    /// A folder's loose files by the other choice, from the database. Only the pictures aren't kept there: the files of a
    /// folder album with a cover are read, to know whether they all have the same one. Null when that isn't possible now.
    /// </summary>
    private async Task<FolderForCount?> GroupForCount(FolderToGroup folder, CancellationToken cancellationToken)
    {
        var ownAlbums = folder.Loose.Where(IsOwnAlbum).ToList();
        if (_albumsWithoutName == AlbumsWithoutName.UnknownAlbum && ownAlbums.Count == 0 && folder.Loose.All(f => f.HasCover))
        {
            var (tracks, withoutAudio, filesLeft) = await ReadAgain(folder.Loose, cancellationToken);
            return filesLeft ? null : new FolderForCount(GroupFolder(folder, tracks, AsRead(tracks, withoutAudio)));
        }

        // With Unknown Album, the files on an album named after the folder are the ones that all have one picture
        string? PictureOf(StoredFile file) =>
            IsOwnAlbum(file) ? file.Path
            : _albumsWithoutName == AlbumsWithoutName.FolderName && !UnknownAlbum.Is(file.GroupKey) ? file.Directory
            : null;
        var files = folder.Loose.DistinctBy(f => f.Path, StringComparer.Ordinal).ToList();
        return new FolderForCount(GroupFolder(folder, files.Select(StoredTags).ToList(),
            files.ToDictionary(f => f.Path, f => new LooseFiles.File(f.Path, PictureOf(f)), StringComparer.Ordinal)));
    }

    private static bool IsOwnAlbum(StoredFile file) => file.GroupKey?.StartsWith(LooseFiles.KeyPrefix, StringComparison.Ordinal) == true;
}
