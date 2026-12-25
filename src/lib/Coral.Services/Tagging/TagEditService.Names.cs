using System.Text;
using System.Text.RegularExpressions;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>Tag to filename: files get the names the app made from their tags, in their own folder.</summary>
public partial class TagEditService
{
    public const string SameNameReason = "Some files would get the same name.";

    private static string TakenReason(string? name) => $"Another file is named {name}.";

    private sealed record NewName(Guid TrackId, string Path, string Target, string Root)
    {
        public string Name => System.IO.Path.GetFileName(Target);
    }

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
        return new NamesCheckDto(
            files.Except(order).ToDictionary(f => f.TrackId, f => ProblemOf(f.Name) ?? NameProblem.Taken),
            files.Select(f => Path.GetDirectoryName(f.Path)!).Distinct().Where(Directory.Exists)
                .Any(folder => Directory.EnumerateFiles(folder).Any(f => f.EndsWith(".cue", StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>Renames the files: one save, one undo, a result per file. A file whose name can't be used keeps its own.</summary>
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
            .Select(f => Result(f, new TagWriteResult(TagWriteOutcome.NameTaken, f.Name), ProblemOf(f.Name))).ToList();
        var folders = new FolderNames(files.Select(f => f.Path));
        foreach (var file in order)
        {
            _progress.Set(userId, SaveKind.Tags, results.Count, files.Count);
            var renamed = await RenameOne(userId, record, file, folders);
            if (renamed.Ok)
                folders.Move(file.Path, file.Target);
            results.Add(Result(file, renamed));
        }
        Finish(userId, record);
        var saved = results.Count(r => r.Outcome == FileOutcome.Saved);
        return new TagsSaveResultDto(results, saved, saved > 0);

        static FileResultDto Result(NewName file, TagWriteResult result, NameProblem? problem = null) =>
            new(file.TrackId, Path.GetFileName(result.Ok ? file.Target : file.Path), result.Ok ? FileOutcome.Saved : FileOutcome.NotSaved,
                result.Ok ? null : problem switch
                {
                    NameProblem.Reserved => $"Windows cannot use the name {file.Name}.",
                    NameProblem.TooLong => "The new name is too long.",
                    _ => Reason(result),
                }, false);
    }

    private async Task<TagWriteResult> RenameOne(Guid userId, TagOperation record, NewName file, FolderNames folders)
    {
        if (!LibraryPaths.IsInside(file.Path, file.Root))
            return new TagWriteResult(TagWriteOutcome.Outside);
        // A file before it that could not be renamed still has the name
        if (!folders.Free(file.Path, file.Target))
            return new TagWriteResult(TagWriteOutcome.NameTaken, file.Name);
        var step = new TagStep { Path = file.Path, Target = file.Target, TrackId = file.TrackId, Renames = true };
        record.Steps.Add(step);
        var result = await RunRename(userId, record, step);
        if (!result.Ok)
        {
            record.Steps.Remove(step);
            steps.Journal(userId, record);
        }
        return result;
    }

    /// <summary>The files that get a new name. Two tracks can be one file (in two music folders): it is renamed once.</summary>
    private async Task<List<NewName>> FilesOf(IReadOnlyList<TrackNameDto> names, CancellationToken cancellationToken)
    {
        var ids = names.Select(n => n.TrackId).ToList();
        var tracks = await context.Tracks.AsNoTracking().Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.AudioFile.FilePath, t.AudioFile.Library.LibraryPath }).ToDictionaryAsync(t => t.Id, cancellationToken);
        var files = new List<NewName>();
        foreach (var name in names.Where(n => tracks.ContainsKey(n.TrackId)))
        {
            var track = tracks[name.TrackId];
            // Never out of its folder, never another type, and only what every system can store (":" is a stream on Windows)
            if (name.FileName.Any(c => c < ' ' || "\\/:*?\"<>|".Contains(c)) || Path.GetExtension(name.FileName) != Path.GetExtension(track.FilePath)
                || Path.GetFileNameWithoutExtension(name.FileName).TrimEnd(' ', '.') is "")
                throw new ArgumentException($"\"{name.FileName}\" cannot be the name of this file.");
            files.Add(new NewName(track.Id, track.FilePath, Path.Combine(Path.GetDirectoryName(track.FilePath)!, name.FileName), track.LibraryPath));
        }
        files = files.DistinctBy(f => f.Path).Where(f => f.Path != f.Target).ToList();
        return files.DistinctBy(f => FolderNames.Key(f.Target)).Count() == files.Count ? files : throw new ArgumentException(SameNameReason);
    }

    /// <summary>
    /// The files in the order they can be renamed: a name another file leaves is free after that one. Left out: a name
    /// that can't be used, one that stays taken, and files that would swap names in a circle.
    /// </summary>
    private static List<NewName> InOrder(List<NewName> files)
    {
        var folders = new FolderNames(files.Select(f => f.Path));
        var order = new List<NewName>();
        var waiting = files.Where(f => ProblemOf(f.Name) == null).ToList();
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
            return new TagWriteResult(Directory.Exists(Path.GetDirectoryName(step.Path)) ? TagWriteOutcome.ChangedSince : TagWriteOutcome.DriveGone);
        step.Old = FileProof.Of(step.Path);
        steps.Journal(userId, operation);
        try
        {
            steps.Rename(step.Path, step.Target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Renamed all the same, or its folder is away: the recovery finds out
            if (!IsAt(step.Path, step.Old))
                throw;
            if (!new FolderNames([step.Path]).Free(step.Path, step.Target))
                return new TagWriteResult(TagWriteOutcome.NameTaken, Path.GetFileName(step.Target));
            return e is UnauthorizedAccessException ? new TagWriteResult(TagWriteOutcome.NoAccess) : TagWriter.SwapFailed(e, step.Path);
        }
        // Only a name with accents can be listed otherwise
        if (!Path.GetFileName(step.Target).IsNormalized(NormalizationForm.FormD))
            step.Target = Listed(step.Target) ?? step.Target;
        await MovePath(step);
        step.State = TagStepState.Done;
        steps.Journal(userId, operation);
        return TagWriteResult.Written;
    }

    /// <summary>
    /// The library follows a renamed file: every track of it, and the album of a file that is one of its own
    /// (<see cref="LooseFiles"/>). The scan finds that album by the file's path, and by its name without a title.
    /// </summary>
    private async Task MovePath(TagStep step)
    {
        var tracks = await context.Tracks.Include(t => t.AudioFile).Include(t => t.Album)
            .Where(t => t.AudioFile.FilePath == step.Path).ToListAsync(CancellationToken.None);
        var (oldKey, newKey) = (LooseFiles.GroupKey(step.Path), LooseFiles.GroupKey(step.Target));
        foreach (var track in tracks)
        {
            track.AudioFile.FilePath = step.Target;
            if (track.OwnGroupKey != oldKey && track.Album.GroupKey != oldKey)
                continue;
            var rows = await context.TagOverrides.Where(o => o.TrackId == track.Id && o.Key == TagKeys.Title).ToDictionaryAsync(o => o.Key, o => o.Value);
            var name = AtlFile.Read(step.Target, file =>
            {
                AtlOverrides.Apply(file, rows);
                return LooseFiles.AlbumName(file);
            });
            if (track.OwnGroupKey == oldKey)
                (track.OwnGroupKey, track.OwnAlbumName) = (newKey, name);
            if (track.Album.GroupKey == oldKey)
                (track.Album.GroupKey, track.Album.Name) = (newKey, name);
        }
        await steps.SaveDatabase(context, CancellationToken.None);
    }

    /// <summary>The rename the other way round, while the library has the file under the new name and the old one is free.</summary>
    private async Task<TagWriteResult> UndoRename(Guid userId, TagOperation operation, TagStep step)
    {
        StopIfAway(step.Path);
        if (!IsListed(step.Path) || !await context.AudioFiles.AnyAsync(f => f.FilePath == step.Path))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        return new FolderNames([step.Path]).Free(step.Path, step.Target)
            ? await RunRename(userId, operation, step)
            : new TagWriteResult(TagWriteOutcome.NameTaken, Path.GetFileName(step.Target));
    }

    /// <summary>A rename that was cut off: done when the file is under its new name, and then the library follows it.</summary>
    private async Task RecoverRename(Guid userId, TagOperation operation, TagStep step)
    {
        var target = Listed(step.Target);
        var renamed = target != null && step.Old is { } old && old.SameAs(target) && !IsAt(step.Path, old);
        if (renamed)
        {
            step.Target = target!;
            await MovePath(step);
        }
        step.State = renamed ? TagStepState.Done : TagStepState.Planned;
        steps.Journal(userId, operation);
    }

    /// <summary>
    /// The file as its folder lists it, null when it isn't there. A Mac's HFS+ drive stores "é" as "e" and an accent:
    /// the scan compares the library's paths with that spelling, and deletes the track of a file it doesn't find.
    /// </summary>
    private static string? Listed(string path)
    {
        var name = Path.GetFileName(path).Normalize();
        var spelled = Directory.EnumerateFiles(Path.GetDirectoryName(path)!).Where(f => Path.GetFileName(f).Normalize() == name).ToList();
        return spelled.Contains(path) ? path : spelled.FirstOrDefault();
    }

    /// <summary>
    /// Whether the folder lists a file spelled so. File.Exists ignores case on Windows and macOS: after a rename from
    /// "tide" to "Tide" it finds both.
    /// </summary>
    private static bool IsListed(string path) => Directory.EnumerateFiles(Path.GetDirectoryName(path)!).Contains(path);

    private static bool IsAt(string path, FileProof file) => file.SameAs(path) && IsListed(path);
}
