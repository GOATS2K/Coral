using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ScanPaths = Coral.Services.Indexer.LibraryPaths;

namespace Coral.Services.Tagging;

/// <summary>Tag to filename with folders in the template: where a file goes, the rest of the album's folder, and folders left empty.</summary>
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

    // MARK: The rest of an album's folder

    /// <summary>Ableton's file for a tune: "tune.flac.asd" next to "tune.flac". Ableton finds it by that name alone.</summary>
    private static string AbletonFile(string path) => path + ".asd";

    private sealed record RestFile(string Path)
    {
        public required string Target { get; set; }
        /// <summary>Systems make it by themselves, so nobody has to know that it stays.</summary>
        public bool IsSystems => IsSystemFile(Path);
    }

    private static bool IsSystemFile(string path) => System.IO.Path.GetFileName(path).ToLowerInvariant() is ".ds_store" or "thumbs.db" or "desktop.ini";

    /// <summary>What goes along when all music of an album's folder goes to one album folder: every other file in it.</summary>
    private sealed record RestFolder(string From, string To, string Root)
    {
        public List<RestFile> Files { get; } = [];
        /// <summary>The folder itself and those in it.</summary>
        public List<string> Folders { get; } = [];
        /// <summary>False when something in it is left where it is: a link, or a music folder.</summary>
        public bool Whole { get; set; } = true;
    }

    /// <summary>
    /// The album folders that go whole: every music file in them and below goes to one album folder (CD1 and CD2 count as
    /// their parent). Never a music folder itself.
    /// </summary>
    private static List<RestFolder> RestMoves(List<NewName> files, List<string> musicFolders)
    {
        var goesTo = files.ToDictionary(f => f.Path, f => AlbumIdentity.AlbumDirectory(f.Target));
        var goesIn = files.ToDictionary(f => f.Path, f => FolderOf(f.Target));
        var rest = new List<RestFolder>();
        foreach (var album in files.Where(f => f.Moves).GroupBy(f => goesTo[f.Path]))
        {
            var folders = new List<RestFolder>();
            foreach (var from in AlbumFolders([.. album]).Where(from => !folders.Any(f => ScanPaths.IsInside(from, f.From))))
            {
                var root = album.First(f => ScanPaths.IsInside(f.Path, from)).Root;
                // A file that isn't there (its drive is away, or it was deleted) can't move, so the rest stays
                if (from.Length <= root.Length || files.Any(f => ScanPaths.IsInside(f.Path, from) && !File.Exists(f.Path))
                    || !MusicIn(from).All(m => (goesTo.GetValueOrDefault(m) ?? AlbumIdentity.AlbumDirectory(m)) == album.Key))
                    continue;
                var folder = new RestFolder(from, album.Key, root);
                Collect(folder, from, album.Key);
                folders.Add(folder);
            }
            // The cover: Coral looks for it next to the music and in the album's folder. A disc that keeps music keeps its own
            var others = folders.SelectMany(f => f.Files).ToList();
            if (AlbumArtworkSource.FolderImage(album.Key) == null && !others.Any(f => FolderOf(f.Target) == album.Key && AlbumArtworkSource.IsImage(f.Path))
                && album.Select(f => FolderOf(f.Path)).Distinct().Order(StringComparer.Ordinal).Select(AlbumArtworkSource.FolderImage)
                    .Select(image => others.Find(f => f.Path == image))
                    .FirstOrDefault(f => f != null && MusicIn(FolderOf(f.Path), below: false).All(m => FolderAfter(m) != FolderOf(f.Path))) is { } cover)
                cover.Target = Path.Combine(album.Key, Path.GetFileName(cover.Path));
            folders.ForEach(f => f.Files.RemoveAll(file => file.Path == file.Target));
            rest.AddRange(folders);

            void Collect(RestFolder into, string folder, string target)
            {
                into.Folders.Add(folder);
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0 }))
                {
                    var path = Path.Combine(folder, entry.Name);
                    // The new folder can be below the old one
                    if (path == into.To)
                        continue;
                    if (entry.LinkTarget != null || musicFolders.Any(m => ScanPaths.Comparer.Equals(Path.TrimEndingDirectorySeparator(m), path)))
                        into.Whole = false;
                    else if (entry is DirectoryInfo)
                        Collect(into, path, DiscFolderOf(path) ?? Path.Combine(target, entry.Name));
                    // A tune takes its own Ableton file along
                    else if (!DirectoryScanner.IsAudioPath(path) && !album.Any(f => AbletonFile(f.Path) == path))
                        into.Files.Add(new RestFile(path) { Target = Path.Combine(target, entry.Name) });
                }
            }

            // Where all of a folder's music goes, when that is a disc folder with no other music, also none that is there already
            string? DiscFolderOf(string folder) =>
                album.FirstOrDefault(f => FolderOf(f.Path) == folder) is { } one && FolderOf(one.Target) is var disc && disc != album.Key
                && MusicIn(folder, below: false).All(m => FolderAfter(m) == disc)
                && album.Select(f => f.Path).Concat(Directory.Exists(disc) ? MusicIn(disc, below: false) : [])
                    .All(m => FolderOf(m) == folder || FolderAfter(m) != disc) ? disc : null;
        }
        return rest;

        string FolderAfter(string music) => goesIn.GetValueOrDefault(music) ?? FolderOf(music);
    }

    /// <summary>
    /// The folders the files of an album are in. The one above them ("All Eyez On Me", with Part 01 and Part 02) only when
    /// it alone is named after the album, so never an artist's folder. In doubt the files above stay.
    /// </summary>
    private static List<string> AlbumFolders(List<NewName> files)
    {
        var folders = files.Select(f => AlbumIdentity.AlbumDirectory(f.Path)).Distinct().OrderBy(f => f.Length).ToList();
        var album = files[0].Album;
        return folders.Count > 1 && files.All(f => f.Album.Id == album.Id) && folders.All(f => FolderOf(f) == FolderOf(folders[0]))
            && HasName(FolderOf(folders[0])) && !folders.Any(HasName)
            && !album.Artists.Any(a => AlbumIdentity.Normalize(a) == AlbumIdentity.Normalize(Path.GetFileName(FolderOf(folders[0]))))
            ? [FolderOf(folders[0])] : folders;

        bool HasName(string folder) => AlbumIdentity.Normalize(Path.GetFileName(folder)).Contains(AlbumIdentity.Normalize(album.Name));
    }

    private static IEnumerable<string> MusicIn(string folder, bool below = true) =>
        Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = below, AttributesToSkip = 0 }).Where(DirectoryScanner.IsAudioPath);

    /// <summary>How many old album folders have other files that go along; 0 when something stays in a folder that files leave.</summary>
    private static int OldFolders(List<NewName> files, List<RestFolder> rest)
    {
        var names = new FolderNames(rest.SelectMany(r => r.Files).SelectMany(f => new[] { f.Path, f.Target }));
        return files.Where(f => f.Moves).All(f => rest.Any(r => r.From != r.To && r.Whole && ScanPaths.IsInside(f.Path, r.From))) && rest.All(GoesWhole)
            ? rest.Count(r => r.Files.Any(f => !f.IsSystems)) : 0;

        bool GoesWhole(RestFolder folder)
        {
            foreach (var file in folder.Files.Where(f => !f.IsSystems))
            {
                if (!names.Free(file.Path, file.Target))
                    return false;
                names.Move(file.Path, file.Target);
            }
            return true;
        }
    }

    /// <summary>After the music: the rest of the folders it all left.</summary>
    /// <param name="stayed">The music that could not be renamed.</param>
    /// <returns>The folders that are left, for <see cref="RemoveEmptied"/>.</returns>
    private async Task<List<string>> MoveRest(Guid userId, TagOperation record, List<RestFolder> rest, List<string> stayed, FolderNames names, List<FileResultDto> results)
    {
        var left = new List<string>();
        foreach (var folder in rest)
        {
            // A file that stayed keeps the rest with it. The new folder can be below the old one
            if (stayed.Any(m => ScanPaths.IsInside(m, folder.From))
                || MusicIn(folder.From).Any(m => AlbumIdentity.AlbumDirectory(m).Normalize() != folder.To.Normalize()))
                continue;
            foreach (var file in folder.Files)
                await MoveAlong(userId, record, file.Path, file.Target, folder.Root, names, results);
            if (folder.From != folder.To)
                left.AddRange(folder.Folders);
        }
        return left;
    }

    /// <summary>Moves a file that isn't a track, never over another one. One that can't move stays, and says why.</summary>
    private async Task MoveAlong(Guid userId, TagOperation record, string path, string target, string root, FolderNames names, List<FileResultDto> results)
    {
        var moved = await RenameOne(userId, record, new TagStep { Path = path, Target = target, Renames = true }, root, names);
        if (!moved.Ok && !StaysUnsaid(path, moved))
            results.Add(new FileResultDto(Guid.Empty, Path.GetFileName(path), FileOutcome.NotSaved, Reason(moved), false));
    }

    /// <summary>A system's own file that is in the way, or gone: it helps nobody to read about it.</summary>
    private static bool StaysUnsaid(string path, TagWriteResult result) =>
        IsSystemFile(path) && result.Outcome is (TagWriteOutcome.NameTaken or TagWriteOutcome.ChangedSince);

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
