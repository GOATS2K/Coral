using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ScanPaths = Coral.Services.Indexer.LibraryPaths;

namespace Coral.Services.Tagging;

/// <summary>Tag to filename with folders in the template: where a file goes, the album's cover image, and folders left empty.</summary>
public partial class TagEditService
{
    public const string NoSuchFolder = "Coral doesn’t have this music folder.";
    public const string UnreachableReason = "Coral cannot reach the new folder.";
    public const string OtherDriveReason = "This folder is on another drive.";

    private static string FolderOf(string path) => Path.GetDirectoryName(path)!;

    private Task<List<string>> MusicFolders(CancellationToken cancellationToken) =>
        context.MusicLibraries.Select(l => l.LibraryPath).ToListAsync(cancellationToken);

    /// <summary>
    /// The innermost music folder a path is in, spelled as in the path. By path: a larger music folder can have taken
    /// in the one a move started in.
    /// </summary>
    private static string? RootOf(string path, IEnumerable<string> musicFolders) =>
        musicFolders.Select(Path.TrimEndingDirectorySeparator).Where(root => ScanPaths.IsInside(path, root))
            .MaxBy(root => root.Length) is { } root ? path[..root.Length] : null;

    private static string RelativeFolder(string root, string path) =>
        Path.GetRelativePath(root, FolderOf(path)) is var folder && folder == "." ? "" : folder.Replace(Path.DirectorySeparatorChar, '/');

    // MARK: Finding a folder

    /// <param name="Folder">The folder as the disk spells it; the part that doesn't exist yet as asked.</param>
    private sealed record Place(string Folder, NameProblem? Problem = null);

    /// <summary>Folders in a music folder, each spelled one way: as the disk lists it, else as the first file asked for it.</summary>
    private sealed class FolderPlaces(TagEditService service, string root)
    {
        private readonly Dictionary<string, Place> _places = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _new = new(StringComparer.Ordinal);

        public async Task<Place> Find(string folder)
        {
            if (!_places.TryGetValue(folder, out var place))
                _places[folder] = place = await Look(folder);
            return place;
        }

        /// <summary>
        /// Goes down to the last folder that exists. It is away, never gone, when the music folder is missing, when a name
        /// is listed and does not open (a link to a drive), or when it is empty while Coral has tracks in it: an unplugged
        /// drive leaves such a folder.
        /// </summary>
        private async Task<Place> Look(string folder)
        {
            var at = Path.TrimEndingDirectorySeparator(root);
            if (!Directory.Exists(at))
                return new Place(folder, NameProblem.Unreachable);
            var there = at;
            try
            {
                foreach (var part in folder.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    var key = FolderNames.Key(Path.Combine(at, part));
                    var listed = at != there ? null : Directory.EnumerateFileSystemEntries(at).Where(e => FolderNames.Key(e) == key)
                        .OrderByDescending(e => Path.GetFileName(e) == part).ThenBy(e => e, StringComparer.Ordinal).FirstOrDefault();
                    if (listed == null)
                    {
                        _new.TryAdd(key, Path.Combine(at, part));
                        at = _new[key];
                    }
                    else if (Directory.Exists(listed))
                        at = there = listed;
                    else
                        // File.Exists says yes to a link that leads nowhere
                        return new Place(folder, new FileInfo(listed).LinkTarget == null ? NameProblem.Taken : NameProblem.Unreachable);
                }
                return await service.IsEmptyWithTracks(there) ? new Place(at, NameProblem.Unreachable) : new Place(at);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new Place(folder, NameProblem.Unreachable);
            }
        }
    }

    private async Task<bool> IsEmptyWithTracks(string folder)
    {
        if (Directory.EnumerateFileSystemEntries(folder).Any())
            return false;
        var inside = folder + Path.DirectorySeparatorChar;
        return await context.AudioFiles.AnyAsync(f => f.FilePath.StartsWith(inside))
            || await context.RememberedTracks.AnyAsync(t => t.FilePath.StartsWith(inside));
    }

    /// <summary>Whether a file that isn't in its folder may only be on a drive that is away.</summary>
    private async Task<bool> IsAway(string path, string root) =>
        (await new FolderPlaces(this, root).Find(RelativeFolder(root, path))).Problem == NameProblem.Unreachable;

    // MARK: Making and removing folders

    /// <summary>A folder and the ones above it that don't exist yet, deepest first.</summary>
    private static List<string> Missing(string folder)
    {
        var missing = new List<string>();
        for (var at = folder; !Directory.Exists(at) && Path.GetDirectoryName(at) is { } above; at = above)
            missing.Add(at);
        return missing;
    }

    /// <summary>Folders that a move emptied go, and the ones above them that are empty then. Never a music folder.</summary>
    /// <param name="left">The folders files just moved out of.</param>
    /// <param name="made">The folders they were to move to: one that is empty and has tracks is on a drive that is away.</param>
    private async Task RemoveEmptied(IEnumerable<string> left, IEnumerable<string> made, List<string> musicFolders)
    {
        var emptied = left.ToHashSet();
        foreach (var folder in emptied.Concat(made).Distinct().ToList())
        {
            if (RootOf(folder, musicFolders) is not { } root)
                continue;
            try
            {
                for (var at = folder; at.Length > root.Length && !musicFolders.Any(m => ScanPaths.Comparer.Equals(Path.TrimEndingDirectorySeparator(m), at)); at = FolderOf(at))
                {
                    if (!Directory.Exists(at))
                        continue;
                    if (Directory.EnumerateFileSystemEntries(at).Any() || (!emptied.Contains(folder) && await IsEmptyWithTracks(at)))
                        break;
                    steps.RemoveFolder(at);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The files are where they belong; an empty folder that stays is no reason to take them back
                logger.LogInformation(e, "Kept the empty folder {Folder}", folder);
            }
        }
    }

    // MARK: The cover image

    /// <param name="From">The folder whose music all goes to one album folder.</param>
    private sealed record CoverMove(string From, string Image, string AlbumFolder);

    /// <summary>
    /// The cover images that go along: every music file in the image's folder and below it goes to one new album folder
    /// (CD1 and CD2 count as their parent), which has no other music and no image.
    /// </summary>
    private static List<CoverMove> CoverMoves(List<NewName> files)
    {
        var goesTo = files.ToDictionary(f => f.Path, f => AlbumIdentity.AlbumDirectory(f.Target));
        var folders = new SortedDictionary<string, string>(StringComparer.Ordinal);
        // A file that isn't there (its drive is away, or it was deleted) can't move, so the images of its folders stay
        var stays = files.Where(f => f.Moves && !File.Exists(f.Path)).SelectMany(f => Above(f.Path)).ToHashSet();
        foreach (var file in files.Where(f => f.Moves))
        {
            for (var at = FolderOf(file.Path); at.Length >= file.Root.Length && !folders.ContainsKey(at) && !stays.Contains(at); at = FolderOf(at))
            {
                if (!MusicIn(at).All(m => goesTo.GetValueOrDefault(m) == goesTo[file.Path]))
                {
                    stays.Add(at);
                    break;
                }
                folders[at] = goesTo[file.Path];
                if (Path.GetPathRoot(at) == at)
                    break;
            }
        }
        var covers = new List<CoverMove>();
        // The deepest first: the album's own image, and not one of the folder above it (an artist's picture)
        foreach (var (folder, to) in folders.OrderByDescending(f => f.Key.Count(c => c == Path.DirectorySeparatorChar)))
        {
            if (to != folder && covers.All(c => c.AlbumFolder != to) && AlbumArtworkSource.FolderImage(folder) is { } image && HasRoom(to))
                covers.Add(new CoverMove(folder, image, to));
        }
        return covers;

        static IEnumerable<string> Above(string path)
        {
            for (var at = Path.GetDirectoryName(path); at != null; at = Path.GetDirectoryName(at))
                yield return at;
        }

        bool HasRoom(string album) => !Directory.Exists(album)
            || Directory.EnumerateDirectories(album).Where(d => AlbumIdentity.DiscFolderNumber(d) != null).Append(album)
                .All(f => AlbumArtworkSource.FolderImage(f) == null && MusicIn(f, below: false).All(m => goesTo.GetValueOrDefault(m) == album));
    }

    private static IEnumerable<string> MusicIn(string folder, bool below = true) =>
        Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = below, AttributesToSkip = 0 }).Where(DirectoryScanner.IsAudioPath);

    /// <summary>How many images move; none unless every album folder that files move to gets one.</summary>
    private static int CoverImages(List<NewName> files)
    {
        var covers = CoverMoves(files);
        return files.Where(f => f.Moves).All(f => covers.Any(c => c.AlbumFolder == AlbumIdentity.AlbumDirectory(f.Target))) ? covers.Count : 0;
    }

    /// <summary>After the music: the images whose folders it all left. One that can't move stays, and says why.</summary>
    private async Task MoveCovers(Guid userId, TagOperation record, List<CoverMove> covers, List<FileResultDto> results)
    {
        foreach (var cover in covers)
        {
            // A file that stayed keeps the image with it. The new folder can be below the old one
            if (MusicIn(cover.From).Any(m => AlbumIdentity.AlbumDirectory(m).Normalize() != cover.AlbumFolder.Normalize()))
                continue;
            var step = new TagStep { Path = cover.Image, Target = Path.Combine(cover.AlbumFolder, Path.GetFileName(cover.Image)), Renames = true };
            var moved = await RunNewStep(userId, record, step);
            if (!moved.Ok)
                results.Add(new FileResultDto(Guid.Empty, Path.GetFileName(cover.Image), FileOutcome.NotSaved, Reason(moved), false));
        }
    }

    // MARK: Albums that are found by their folder

    /// <summary>
    /// An album without an album artist has its folder in its key (<see cref="AlbumIdentity"/>). The key follows once no
    /// track is left in the old folder, so the album keeps its id. Not when the new folder has the same album already: the
    /// scan then puts the tracks there, and leads the old id to it.
    /// </summary>
    private async Task MoveFolderKeys(TagStep step, List<Database.Models.Track> tracks, List<Database.Models.RememberedTrack> remembered)
    {
        var (from, to) = (AlbumIdentity.AlbumDirectory(step.Path), AlbumIdentity.AlbumDirectory(step.Target));
        var (oldKey, newKey) = (AlbumIdentity.FolderKey(step.Path), AlbumIdentity.FolderKey(step.Target));
        if (oldKey == newKey)
            return;
        foreach (var track in tracks.Where(t => t.OwnGroupKey == oldKey))
            track.OwnGroupKey = newKey;
        var (inside, moved) = (from + Path.DirectorySeparatorChar, to + Path.DirectorySeparatorChar);
        // With the new folder below the old one, a track there has moved. With it above, those in the old one are still there
        var below = moved.StartsWith(inside, StringComparison.Ordinal);
        foreach (var album in tracks.Select(t => t.Album).DistinctBy(a => a.Id))
        {
            if (Moved(album.GroupKey) is not { } key
                || await context.Tracks.AnyAsync(t => t.AlbumId == album.Id && t.AudioFile.FilePath != step.Path
                    && t.AudioFile.FilePath.StartsWith(inside) && !(below && t.AudioFile.FilePath.StartsWith(moved)))
                || await context.Albums.AnyAsync(a => a.Id != album.Id && a.GroupKey == key && a.Name == album.Name
                    && a.ReleaseYear == album.ReleaseYear && a.DiscTotal == album.DiscTotal && a.TrackTotal == album.TrackTotal))
                continue;
            album.GroupKey = key;
            foreach (var redirect in await context.AlbumRedirects.Where(r => r.ToAlbumId == album.Id && r.GroupKey == oldKey).ToListAsync())
                redirect.GroupKey = newKey;
        }
        if (remembered.Count == 0)
            return;
        var gone = await context.RememberedAlbums.Where(a => a.GroupKey == oldKey || a.GroupKey == "join:" + oldKey).ToListAsync();
        foreach (var album in gone.Where(a => remembered.Any(t => a.TrackIds.Contains(t.Id))))
        {
            if (!await context.RememberedTracks.AnyAsync(t => album.TrackIds.Contains(t.Id) && t.FilePath != step.Path
                    && t.FilePath.StartsWith(inside) && !(below && t.FilePath.StartsWith(moved))))
                album.GroupKey = Moved(album.GroupKey);
        }

        string? Moved(string? key) => key == oldKey ? newKey : key == "join:" + oldKey ? "join:" + newKey : null;
    }

    // MARK: A music folder that is removed

    /// <summary>
    /// Before a music folder is removed: a change in it that isn't finished (its drive is away) gets a record of its own.
    /// It no longer holds up the user's saves, and goes back when the folder is in Coral again.
    /// </summary>
    public void SetAside(string musicFolder)
    {
        foreach (var (userId, operation) in undo.All().Where(r => !r.Record.Finished && r.Record.Steps.Any(s => ScanPaths.IsInside(s.Path, musicFolder))).ToList())
        {
            logger.LogWarning("A change in {Folder} is not done. Coral finishes it when the folder is added again.", musicFolder);
            undo.SetAside(userId, operation);
        }
    }

    // MARK: Spelling

    /// <summary>
    /// A path as its folders list it, null when it isn't there. A Mac's HFS+ drive stores "é" as "e" and an accent: the
    /// scan compares the library's paths with that spelling, and deletes the track of a file it doesn't find.
    /// </summary>
    /// <param name="like">A path the library has: what the two share is spelled as there.</param>
    private static string? Listed(string path, string like)
    {
        var at = FolderOf(path);
        while (!like.StartsWith(Path.TrimEndingDirectorySeparator(at) + Path.DirectorySeparatorChar, StringComparison.Ordinal) && Path.GetDirectoryName(at) is { } above)
            at = above;
        foreach (var part in Path.GetRelativePath(at, path).Split(Path.DirectorySeparatorChar))
        {
            if (!Directory.Exists(at))
                return null;
            var name = part.Normalize();
            var spelled = Directory.EnumerateFileSystemEntries(at).Where(f => Path.GetFileName(f).Normalize() == name).ToList();
            if ((spelled.FirstOrDefault(f => Path.GetFileName(f) == part) ?? spelled.FirstOrDefault()) is not { } found)
                return null;
            at = found;
        }
        return at;
    }

    /// <summary>
    /// Whether the folder lists a file spelled so. File.Exists ignores case on Windows and macOS: after a rename from
    /// "tide" to "Tide" it finds both.
    /// </summary>
    private static bool IsListed(string path) => Directory.Exists(FolderOf(path)) && Directory.EnumerateFiles(FolderOf(path)).Contains(path);

    private static bool IsAt(string path, FileProof file) => file.SameAs(path) && IsListed(path);
}
