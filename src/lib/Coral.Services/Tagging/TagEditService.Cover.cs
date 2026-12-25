using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>
/// The cover of an album: replaced or removed in the files, in the album's folder, or only in Coral. A file's cover is
/// one more change of a tag save (<see cref="TagKeys.Cover"/>), so files, waiting writes and Undo work as for tags.
/// </summary>
public partial class TagEditService
{
    public const string NoAlbumNameReason = "This file has no album name.";

    private async Task<List<EditedTrack>> AlbumTracks(Guid albumId, CancellationToken cancellationToken) =>
        await Load(await context.Tracks.Where(t => t.AlbumId == albumId).OrderBy(t => t.DiscNumber).ThenBy(t => t.TrackNumber)
            .Select(t => t.Id).ToListAsync(cancellationToken), cancellationToken);

    /// <summary>Whether the album is alone in its folder, so its cover can be an image there.</summary>
    public async Task<bool> OffersFolder(Guid albumId, CancellationToken cancellationToken) =>
        await FolderOf(albumId, cancellationToken) != null;

    /// <summary>The folder of the album (CD1 and CD2 count as one) when no other album has a file in it; else null.</summary>
    private async Task<string?> FolderOf(Guid albumId, CancellationToken cancellationToken)
    {
        var tracks = await context.Tracks.AsNoTracking().Where(t => t.AlbumId == albumId)
            .Select(t => new { t.OwnAlbumTagged, t.AudioFile.FilePath, t.AudioFile.Library.LibraryPath }).ToListAsync(cancellationToken);
        if (tracks.All(t => t.OwnAlbumTagged == false) || tracks.Select(t => AlbumIdentity.AlbumDirectory(t.FilePath)).Distinct().ToList() is not [var folder]
            || !LibraryPaths.IsInside(folder, tracks[0].LibraryPath))
            return null;
        var prefix = folder + Path.DirectorySeparatorChar;
        var others = await context.Tracks.AsNoTracking().Where(t => t.AlbumId != albumId && t.AudioFile.FilePath.StartsWith(prefix))
            .Select(t => t.AudioFile.FilePath).ToListAsync(cancellationToken);
        return others.Any(p => AlbumIdentity.AlbumDirectory(p) == folder) ? null : folder;
    }

    /// <summary>Gives the album a new cover, or none, for all its tracks. One save, one Undo.</summary>
    /// <param name="only">"Save in Coral" for files that failed: just these tracks. An image that failed has the empty id: all tracks.</param>
    /// <param name="joins">The save those files failed in: this one joins it, so one Undo takes back both.</param>
    /// <exception cref="ArgumentException">The picture can't be a cover, or Folder isn't offered.</exception>
    /// <returns>Null when there is no such album.</returns>
    public async Task<TagsSaveResultDto?> SaveCover(Guid userId, Guid albumId, byte[]? picture, CoverTarget saveTo,
        IReadOnlyCollection<Guid>? only, string? joins, CancellationToken cancellationToken)
    {
        var result = await queue.Run(ct => Guarded(userId, async () =>
        {
            var tracks = await AlbumTracks(albumId, ct);
            if (tracks.Count == 0)
                return null;
            var folder = saveTo == CoverTarget.Folder
                ? await FolderOf(albumId, ct) ?? throw new ArgumentException("Other albums are in this folder.")
                : null;
            var name = picture == null ? null : CoverStore.Add(picture);
            // Begin would delete the save before it, with the only copy of the old pictures
            var record = saveTo == CoverTarget.Coral && joins != null && undo.Read(userId) is { Finished: true, IsUndo: false } last && last.Folder == joins
                ? last
                : undo.Begin(userId);
            await KeepShownCover(userId, record, albumId, ct);

            var value = CoverRows.Value(albumId, name);
            var results = new List<FileResultDto>();
            // The tracks that get a row when the scan would show another cover
            var chosen = only == null || only.Contains(Guid.Empty) ? tracks : tracks.Where(t => only.Contains(t.Track.Id)).ToList();
            if (folder != null)
                await SaveInFolder(userId, record, folder, name, results);
            else if (saveTo == CoverTarget.Files)
            {
                foreach (var track in tracks)
                {
                    // Files without album tags are grouped by their pictures: a new one could split the album
                    if (tracks.All(t => t.Track.OwnAlbumTagged == false))
                        results.Add(new FileResultDto(track.Track.Id, Path.GetFileName(track.Path), FileOutcome.NotSaved, NoAlbumNameReason, true));
                    else
                        await SaveOneFile(userId, record, track, new TrackTagsChangeDto(track.Track.Id, new() { [TagKeys.Cover] = value }), results, ct);
                }
                chosen = tracks.Where(t => results.Any(r => r.TrackId == t.Track.Id && r.Outcome == FileOutcome.Saved)).ToList();
            }
            else
                results.AddRange(chosen.Select(t => new FileResultDto(t.Track.Id, Path.GetFileName(t.Path), FileOutcome.Saved, null, false)));

            var saved = results.Count(r => r.Outcome != FileOutcome.NotSaved);
            if (saved > 0)
            {
                // Files that wait get this cover later. For Folder and Only Coral this choice replaces an older one that waits
                var waiting = saveTo == CoverTarget.Files ? tracks.Where(IsWaiting).ToHashSet() : [];
                var inCoral = saveTo == CoverTarget.Coral || !ScanShows(tracks.Except(waiting), name);
                foreach (var track in chosen)
                {
                    // What the file holds after the write
                    if (saveTo == CoverTarget.Files && name != null)
                        track.FileTags[TagKeys.Cover] = Path.GetFileNameWithoutExtension(name);
                    else if (saveTo == CoverTarget.Files)
                        track.FileTags.Remove(TagKeys.Cover);
                    if (inCoral)
                        SetOverride(track, TagKeys.Cover, value, pending: false, record);
                    else
                        DropOverride(track, TagKeys.Cover, record);
                }
            }
            steps.Journal(userId, record);
            // The rows and the shown cover, in one save of the database
            if (saved > 0)
                await artwork.Show(albumId, name == null ? null : CoverStore.PathOf(name));
            Finish(userId, record);
            return new TagsSaveResultDto(results, saved, saved > 0) { SaveId = record.Folder };
        }, ct));
        if (result != null && saveTo == CoverTarget.Files)
            await refresh.Refresh(result.Results.Where(r => r.Outcome == FileOutcome.Saved).Select(r => r.TrackId).ToList(), CancellationToken.None);
        return result;
    }

    /// <summary>The album's cover as Coral shows it goes into the save's folder: what it was made from may be gone.</summary>
    private async Task KeepShownCover(Guid userId, TagOperation record, Guid albumId, CancellationToken cancellationToken)
    {
        if (record.Covers.Count > 0)
            return;
        var shown = (await context.Artworks.AsNoTracking().FirstOrDefaultAsync(a => a.AlbumId == albumId, cancellationToken))?.GetPath(ArtworkSize.Original);
        var kept = File.Exists(shown) ? $"shown{Path.GetExtension(shown)}" : null;
        if (kept != null)
            steps.Create(undo.FileIn(userId, record, kept), await File.ReadAllBytesAsync(shown!, cancellationToken));
        record.Covers.Add(new KeptCover(albumId, kept));
    }

    /// <summary>
    /// The new image as cover.jpg or cover.png, then every other cover image of a type the scan reads goes. When the new
    /// one can't be written, the old ones stay.
    /// </summary>
    private async Task SaveInFolder(Guid userId, TagOperation record, string folder, string? name, List<FileResultDto> results)
    {
        var old = Directory.EnumerateFiles(folder)
            .Where(f => Path.GetFileNameWithoutExtension(f).Equals("cover", StringComparison.OrdinalIgnoreCase)
                        && AlbumArtworkSource.ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Order(StringComparer.Ordinal) // the disk lists them in any order
            .ToList();
        var path = name == null ? null
            : old.FirstOrDefault(f => Path.GetExtension(f).Equals(Path.GetExtension(name), StringComparison.OrdinalIgnoreCase))
              ?? Path.Combine(folder, "cover" + Path.GetExtension(name));
        if (path != null && !await Swap(path, await File.ReadAllBytesAsync(CoverStore.PathOf(name!))))
            return;
        foreach (var image in old.Where(f => f != path))
            await Swap(image, null);
        // Nothing to remove here: the scan's other pictures are hidden by a row
        if (results.Count == 0)
            results.Add(new FileResultDto(Guid.Empty, "", FileOutcome.Saved, null, false));

        async Task<bool> Swap(string image, byte[]? data)
        {
            var result = await SwapImage(userId, record, image, data);
            results.Add(new FileResultDto(Guid.Empty, Path.GetFileName(image), result.Ok ? FileOutcome.Saved : FileOutcome.NotSaved,
                result.Ok ? null : Reason(result), !result.Ok));
            return result.Ok;
        }
    }

    private static bool IsWaiting(EditedTrack track) => track.Overrides.TryGetValue(TagKeys.Cover, out var row) && row.WritePending;

    /// <summary>
    /// Whether a scan shows this cover (a name in <see cref="CoverStore"/>, or null for none) from what is on the disk,
    /// whichever track it looks at: the folder's image, else the file's picture.
    /// </summary>
    private static bool ScanShows(IEnumerable<EditedTrack> tracks, string? name)
    {
        try
        {
            return tracks.All(t => (IndexerService.AlbumFolderImage(t.Path) is { } image
                ? FileHash(image)
                : AtlFile.Read(t.Path, a => AlbumArtworkSource.Picture(a)) is { } picture ? CoverStore.Hash(picture.PictureData) : null)
                == Path.GetFileNameWithoutExtension(name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// A wait that ended: its rows go, as the file holds the values. The cover's row stays, no longer waiting, while a scan
    /// would show another picture.
    /// </summary>
    private async Task EndWait(EditedTrack track, List<TagOverride> rows, CancellationToken cancellationToken)
    {
        if (rows.FirstOrDefault(r => r.Key == TagKeys.Cover) is { } cover)
        {
            var album = await AlbumTracks(track.Track.AlbumId, cancellationToken);
            if (!ScanShows(album.Where(t => t.Track.Id == track.Track.Id || !IsWaiting(t)), CoverRows.Picture(cover.Value!)))
            {
                cover.WritePending = false;
                cover.FileValue = album.First(t => t.Track.Id == track.Track.Id).FileTags.GetValueOrDefault(TagKeys.Cover);
                rows.Remove(cover);
            }
        }
        context.TagOverrides.RemoveRange(rows);
    }
}
