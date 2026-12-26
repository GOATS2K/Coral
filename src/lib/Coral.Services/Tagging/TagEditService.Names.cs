using System.Text;
using System.Text.RegularExpressions;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>Tag to filename: files get the names the app made from their tags, in their own folder or in another one of their music folder.</summary>
public partial class TagEditService
{
    public const string SameNameReason = "Some files would get the same name.";

    private static string TakenReason(string? name) => $"Another file is named {name}.";

    /// <param name="Root">The innermost music folder that has the file.</param>
    /// <param name="Asked">The folder of the request; null: the file stays in its own.</param>
    private sealed record NewName(Guid TrackId, string Path, string Target, string Root, string? Asked, NameProblem? FolderProblem, OldAlbum Album)
    {
        public string Name => System.IO.Path.GetFileName(Target);
        public bool Moves => FolderOf(Path) != FolderOf(Target);
        /// <summary>Why no file may have the name, or be in the folder.</summary>
        public NameProblem? Problem => FolderProblem ?? (Asked?.Split('/') ?? []).Append(Name).Select(ProblemOf).FirstOrDefault(p => p != null);
    }

    private sealed record OldAlbum(Guid Id, string Name, List<string> Artists);

    /// <summary>
    /// The names in some folders, compared as Windows and macOS do on every system: without case, in one Unicode form.
    /// It follows the renames, so a name a file leaves is free for the next one.
    /// </summary>
    private sealed class FolderNames(IEnumerable<string> files)
    {
        private readonly Dictionary<string, int> _names = files.Select(f => Path.GetDirectoryName(f)!).Distinct().Where(Directory.Exists)
            .SelectMany(Directory.EnumerateFileSystemEntries).GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());

        public static string Key(string path) =>
            Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(path).Normalize().ToLowerInvariant());

        /// <summary>Whether no other file has the new name; the file's own may differ from it only in case.</summary>
        public bool Free(string path, string target) => _names.GetValueOrDefault(Key(target)) <= (Key(path) == Key(target) ? 1 : 0);

        public void Move(string path, string target)
        {
            _names[Key(path)] = _names.GetValueOrDefault(Key(path)) - 1;
            _names[Key(target)] = _names.GetValueOrDefault(Key(target)) + 1;
        }
    }

    /// <summary>Which of the names can't be used and why, before anything changes.</summary>
    /// <exception cref="ArgumentException">A name isn't a plain file name of the file's type, or two files have one.</exception>
    public async Task<NamesCheckDto> CheckNames(IReadOnlyList<TrackNameDto> names, CancellationToken cancellationToken)
    {
        var files = await FilesOf(names, cancellationToken);
        var order = InOrder(files);
        return new NamesCheckDto(files.Except(order).ToDictionary(f => f.TrackId, f => f.Problem ?? NameProblem.Taken),
            OldFolders(order, RestMoves(order, await MusicFolders(cancellationToken))),
            files.Where(f => f.Asked != null && f.FolderProblem == null && f.Asked != RelativeFolder(f.Root, f.Target)).DistinctBy(f => f.Asked)
                .ToDictionary(f => f.Asked!, f => RelativeFolder(f.Root, f.Target)));
    }

    /// <summary>
    /// Renames the files, and moves those with a folder there: one save, one undo, a result per file. A file whose name
    /// can't be used keeps its own. The rest of an album's folder goes along when all of its music does, and folders left empty go.
    /// </summary>
    /// <exception cref="ArgumentException">As <see cref="CheckNames"/>.</exception>
    public async Task<TagsSaveResultDto> Rename(Guid userId, IReadOnlyList<TrackNameDto> names, CancellationToken cancellationToken)
    {
        var ids = names.Select(n => n.TrackId).Distinct().ToList();
        var albums = await AlbumsOf(ids);
        try
        {
            var result = await queue.Run(ct => Guarded(userId, () => RenameFiles(userId, names, ct), ct));
            await refresh.Refresh(ids, CancellationToken.None);
            return result with { AlbumMoves = await AlbumMoves(albums) };
        }
        finally
        {
            _progress.Done(userId);
        }
    }

    private async Task<TagsSaveResultDto> RenameFiles(Guid userId, IReadOnlyList<TrackNameDto> names, CancellationToken cancellationToken)
    {
        var files = await FilesOf(names, cancellationToken);
        var order = InOrder(files);
        var record = undo.Begin(userId);
        var results = files.Except(order)
            .Select(f => Result(f, new TagWriteResult(TagWriteOutcome.NameTaken, f.Name), f.Problem)).ToList();
        var musicFolders = await MusicFolders(cancellationToken);
        var rest = RestMoves(order, musicFolders);
        var folders = new FolderNames(files.SelectMany(f => new[] { f.Path, f.Target })
            .Concat(rest.SelectMany(r => r.Files).SelectMany(f => new[] { f.Path, f.Target })));
        var stayed = new List<string>();
        foreach (var file in order)
        {
            _progress.Set(userId, SaveKind.Tags, results.Count, files.Count);
            var renamed = await RenameOne(userId, record,
                new TagStep { Path = file.Path, Target = file.Target, TrackId = file.TrackId, Renames = true }, file.Root, folders);
            results.Add(Result(file, renamed));
            if (!renamed.Ok)
                stayed.Add(file.Path);
            if (renamed.Ok && File.Exists(AbletonFile(file.Path)))
                await MoveAlong(userId, record, AbletonFile(file.Path), AbletonFile(file.Target), file.Root, folders, results);
        }
        var left = await MoveRest(userId, record, rest, stayed, folders, results);
        await RemoveEmptied(record.Steps.Select(s => FolderOf(s.Path)), order.Where(f => f.Moves).Select(f => FolderOf(f.Target)).Concat(left), musicFolders);
        Finish(userId, record);
        var saved = results.Count(r => r.Outcome == FileOutcome.Saved);
        return new TagsSaveResultDto(results, saved, saved > 0);

        static FileResultDto Result(NewName file, TagWriteResult result, NameProblem? problem = null) =>
            new(file.TrackId, Path.GetFileName(result.Ok ? file.Target : file.Path), result.Ok ? FileOutcome.Saved : FileOutcome.NotSaved,
                result.Ok ? null : problem switch
                {
                    NameProblem.Reserved => $"Windows cannot use the name {(file.Asked == null ? file.Name : $"{file.Asked}/{file.Name}")}.",
                    NameProblem.TooLong => "The new name is too long.",
                    NameProblem.Unreachable => UnreachableReason,
                    _ => Reason(result),
                }, false);
    }

    /// <summary>A rename's step, taken out of the record again when it can't be done.</summary>
    private async Task<TagWriteResult> RenameOne(Guid userId, TagOperation record, TagStep step, string root, FolderNames folders)
    {
        // Its new folder too, looked at again just before the move
        if (!LibraryPaths.IsInside(step.Path, root) || !LibraryPaths.IsInside(step.Target, root))
            return new TagWriteResult(TagWriteOutcome.Outside);
        // A file before it that could not be renamed still has the name
        if (!folders.Free(step.Path, step.Target))
            return new TagWriteResult(TagWriteOutcome.NameTaken, Path.GetFileName(step.Target));
        var target = step.Target;
        record.Steps.Add(step);
        var result = await RunRename(userId, record, step);
        if (result.Ok)
            folders.Move(step.Path, target);
        else
        {
            record.Steps.Remove(step);
            steps.Journal(userId, record);
        }
        return result;
    }

    /// <summary>
    /// The files that get a new name or folder. Two tracks can be one file (in two music folders): it is renamed once, and
    /// stays in the inner folder, so in both.
    /// </summary>
    private async Task<List<NewName>> FilesOf(IReadOnlyList<TrackNameDto> names, CancellationToken cancellationToken)
    {
        var ids = names.Select(n => n.TrackId).ToList();
        var tracks = await context.Tracks.AsNoTracking().Where(t => ids.Contains(t.Id))
            .Select(t => new
            {
                t.Id, t.AudioFile.FilePath, t.AudioFile.Library.LibraryPath, t.AudioFile.Library.Removing,
                Album = new OldAlbum(t.AlbumId, t.Album.Name, t.Album.Artists.Select(a => a.Artist.Name).ToList()),
            }).ToDictionaryAsync(t => t.Id, cancellationToken);
        if (tracks.Values.Any(t => t.Removing))
            throw new ArgumentException(NoSuchFolder);
        var musicFolders = await MusicFolders(cancellationToken);
        var places = new Dictionary<string, FolderPlaces>();
        var files = new List<NewName>();
        foreach (var name in names.Where(n => tracks.ContainsKey(n.TrackId)))
        {
            var track = tracks[name.TrackId];
            // Never another type, and only what every system can store
            if (!CanBeStored(name.FileName) || Path.GetExtension(name.FileName) != Path.GetExtension(track.FilePath)
                || Path.GetFileNameWithoutExtension(name.FileName).TrimEnd(' ', '.') is "")
                throw new ArgumentException($"\"{name.FileName}\" cannot be the name of this file.");
            // Never out of the music folder: no part is empty, "." or ".."
            if (name.Folder?.Split('/').All(part => CanBeStored(part) && part == part.Trim().TrimEnd(' ', '.') && part != "") == false)
                throw new ArgumentException($"\"{name.Folder}\" cannot be a folder.");
            var root = RootOf(track.FilePath, musicFolders) ?? track.LibraryPath;
            if (!places.TryGetValue(root, out var inRoot))
                places[root] = inRoot = new FolderPlaces(this, root);
            var place = name.Folder == null ? new Place(FolderOf(track.FilePath)) : await inRoot.Find(name.Folder);
            // A link in the music folder can lead out of it: the check says so already
            if (name.Folder != null && place.Problem == null && !LibraryPaths.IsInside(Path.Combine(place.Folder, name.FileName), root))
                place = new Place(name.Folder, NameProblem.Unreachable);
            // A folder that can't be used is no place to look into: the file's own stands in for it
            files.Add(new NewName(track.Id, track.FilePath, Path.Combine(place.Problem == null ? place.Folder : FolderOf(track.FilePath), name.FileName),
                root, name.Folder, place.Problem, track.Album));
        }
        files = files.DistinctBy(f => f.Path).Where(f => f.Path != f.Target || f.FolderProblem != null).ToList();
        var usable = files.Where(f => f.FolderProblem == null).ToList();
        return usable.DistinctBy(f => FolderNames.Key(f.Target)).Count() == usable.Count ? files : throw new ArgumentException(SameNameReason);
    }

    /// <summary>Only what every system can store in a name (":" is a stream on Windows).</summary>
    private static bool CanBeStored(string name) => !name.Any(c => c < ' ' || "\\/:*?\"<>|".Contains(c));

    /// <summary>
    /// The files in the order they can be renamed: a name another file leaves is free after that one. Left out: a name
    /// that can't be used, one that stays taken, and files that would swap names in a circle.
    /// </summary>
    private static List<NewName> InOrder(List<NewName> files)
    {
        var folders = new FolderNames(files.SelectMany(f => new[] { f.Path, f.Target }));
        var order = new List<NewName>();
        var waiting = files.Where(f => f.Problem == null).ToList();
        int before;
        do
        {
            before = order.Count;
            foreach (var file in waiting.Where(f => folders.Free(f.Path, f.Target)).ToList())
            {
                folders.Move(file.Path, file.Target);
                order.Add(file);
                waiting.Remove(file);
            }
        } while (order.Count > before);
        return order;
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedName();

    private const int LongestName = 255;

    /// <summary>Why no file may have the name. Linux and macOS count its bytes, Windows its letters.</summary>
    private static NameProblem? ProblemOf(string name) =>
        ReservedName().IsMatch(name) ? NameProblem.Reserved
        : (OperatingSystem.IsWindows() ? name.Length : Encoding.UTF8.GetByteCount(name)) > LongestName ? NameProblem.TooLong
        : null;

    // MARK: The step

    /// <summary>A written-down rename, of a save or its Undo: the file first, then its path in the library.</summary>
    private async Task<TagWriteResult> RunRename(Guid userId, TagOperation operation, TagStep step)
    {
        if (!File.Exists(step.Path))
            return new TagWriteResult(Directory.Exists(FolderOf(step.Path)) ? TagWriteOutcome.ChangedSince : TagWriteOutcome.DriveGone);
        step.Old = FileProof.Of(step.Path);
        steps.Journal(userId, operation);
        try
        {
            if (Missing(FolderOf(step.Target)) is { Count: > 0 } missing)
                steps.MakeFolder(missing);
            steps.Rename(step.Path, step.Target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Renamed all the same, or its folder is away: the recovery finds out
            if (!IsAt(step.Path, step.Old))
                throw;
            if (!new FolderNames([step.Path, step.Target]).Free(step.Path, step.Target))
                return new TagWriteResult(TagWriteOutcome.NameTaken, Path.GetFileName(step.Target));
            if (IsOtherDrive(e))
                return new TagWriteResult(TagWriteOutcome.OtherDrive);
            return e is UnauthorizedAccessException ? new TagWriteResult(TagWriteOutcome.NoAccess) : TagWriter.SwapFailed(e, step.Path);
        }
        // Only a name with accents can be listed otherwise
        if (!step.Target.IsNormalized(NormalizationForm.FormD))
            step.Target = Listed(step.Target, step.Path) ?? step.Target;
        await MovePath(step);
        step.State = TagStepState.Done;
        steps.Journal(userId, operation);
        return TagWriteResult.Written;
    }

    /// <summary>ERROR_NOT_SAME_DEVICE (17) on Windows, EXDEV (18) on Linux and macOS: a drive mounted in the music folder.</summary>
    internal static bool IsOtherDrive(Exception e) => OperatingSystem.IsWindows() ? (e.HResult & 0xFFFF) == 17 : e.HResult == 18;

    /// <summary>
    /// The library follows a renamed file: every track of it, and the album of a file that is one of its own
    /// (<see cref="LooseFiles"/>) or that is found by its folder. The scan finds the first by the file's path, and by its
    /// name without a title. What is remembered of the file (TrackMemory) follows too: its music folder can be out of
    /// Coral, or its drive away, while a change that was cut off waits.
    /// </summary>
    private async Task MovePath(TagStep step)
    {
        var tracks = await context.Tracks.Include(t => t.AudioFile).Include(t => t.Album)
            .Where(t => t.AudioFile.FilePath == step.Path).ToListAsync(CancellationToken.None);
        var remembered = await RememberedOf(step);
        await MoveFolderKeys(step, tracks, remembered);
        var (oldKey, newKey) = (LooseFiles.GroupKey(step.Path), LooseFiles.GroupKey(step.Target));
        foreach (var track in tracks)
        {
            track.AudioFile.FilePath = step.Target;
            if (track.OwnGroupKey != oldKey && track.Album.GroupKey != oldKey)
                continue;
            var name = OwnAlbumName(await context.TagOverrides.Where(o => o.TrackId == track.Id && o.Key == TagKeys.Title).ToDictionaryAsync(o => o.Key, o => o.Value));
            if (track.OwnGroupKey == oldKey)
                (track.OwnGroupKey, track.OwnAlbumName) = (newKey, name);
            if (track.Album.GroupKey == oldKey)
                (track.Album.GroupKey, track.Album.Name) = (newKey, name);
        }
        foreach (var track in remembered)
        {
            track.FilePath = step.Target;
            foreach (var album in await context.RememberedAlbums.Where(a => a.GroupKey == oldKey).ToListAsync())
                (album.GroupKey, album.Name) = (newKey, OwnAlbumName(await context.RememberedTagOverrides
                    .Where(o => o.TrackId == track.Id && o.Key == TagKeys.Title).ToDictionaryAsync(o => o.Key, o => o.Value)));
        }
        await steps.SaveDatabase(context, CancellationToken.None);

        string OwnAlbumName(Dictionary<string, string?> title) => AtlFile.Read(step.Target, file =>
        {
            AtlOverrides.Apply(file, title);
            return LooseFiles.AlbumName(file);
        });
    }

    /// <summary>What Coral remembers of the step's file: another file can have been at its path, with another size.</summary>
    private async Task<List<Database.Models.RememberedTrack>> RememberedOf(TagStep step) =>
        step.TrackId == null ? [] : (await context.RememberedTracks.Where(t => t.FilePath == step.Path).ToListAsync())
            .Where(t => t.Id == step.TrackId || t.FileSizeInBytes == step.Old?.Length).ToList();

    /// <summary>
    /// The rename the other way round, while the library (or its memory) has the file under the new name and the old one is
    /// free. The old folder is made again when it is gone, never when it is away.
    /// </summary>
    private async Task<TagWriteResult> UndoRename(Guid userId, TagOperation operation, TagStep step, List<string> musicFolders)
    {
        if (RootOf(step.Path, musicFolders) is not { } root || !LibraryPaths.IsInside(step.Target, root))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        if (!IsListed(step.Path))
            return await IsAway(step.Path, root)
                ? throw new DirectoryNotFoundException($"The folder of {step.Path} can't be reached")
                : new TagWriteResult(TagWriteOutcome.ChangedSince);
        // Any other file goes back as it is now: Ableton writes its own again when it opens the tune
        if (step.TrackId != null && !await context.AudioFiles.AnyAsync(f => f.FilePath == step.Path) && (await RememberedOf(step)).Count == 0)
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        var place = await new FolderPlaces(this, root).Find(RelativeFolder(root, step.Target));
        if (place.Problem != null)
            return new TagWriteResult(place.Problem == NameProblem.Taken ? TagWriteOutcome.NameTaken : TagWriteOutcome.DriveGone, Path.GetFileName(place.Folder));
        step.Target = Path.Combine(place.Folder, Path.GetFileName(step.Target));
        return new FolderNames([step.Path, step.Target]).Free(step.Path, step.Target)
            ? await RunRename(userId, operation, step)
            : new TagWriteResult(TagWriteOutcome.NameTaken, Path.GetFileName(step.Target));
    }

    /// <summary>A rename that was cut off: done when the file is under its new name, and then the library follows it.</summary>
    private async Task RecoverRename(Guid userId, TagOperation operation, TagStep step)
    {
        var target = Listed(step.Target, step.Path);
        var renamed = target != null && step.Old is { } old && old.SameAs(target) && !IsAt(step.Path, old);
        if (renamed)
        {
            step.Target = target!;
            await MovePath(step);
        }
        step.State = renamed ? TagStepState.Done : TagStepState.Planned;
        steps.Journal(userId, operation);
    }
}
