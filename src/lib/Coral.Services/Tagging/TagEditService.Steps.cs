using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Tagging;

/// <summary>A change that isn't done: taken back, or still unfinished and tried again later. Its message is for the user.</summary>
public sealed class TagEditException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Every change to a file runs here, as steps of an operation (<see cref="TagOperation"/>): written down first, then
/// done (<see cref="TagSteps"/>). Saves and their Undo use the same step, and a start recovers
/// them all the same way.
/// </summary>
public partial class TagEditService
{
    /// <summary>Starts or goes on with an operation: not finished until <see cref="Finish"/>, so a start recovers it.</summary>
    private void Open(Guid userId, TagOperation operation)
    {
        operation.Finished = false;
        steps.Journal(userId, operation);
    }

    private void Finish(Guid userId, TagOperation operation)
    {
        operation.Finished = true;
        steps.Journal(userId, operation);
    }

    /// <summary>
    /// A save's swap: the file's old tag is kept in the operation's folder, the step written down, then the copy made
    /// and checked, its proof written down, and only then the swap. A step that can't be done is taken out again.
    /// </summary>
    private async Task<TagWriteResult> SwapIn(Guid userId, TagOperation operation, EditedTrack track, TagChanges changes, FileStamp? expected,
        CancellationToken cancellationToken)
    {
        var path = track.Path;
        byte[] tag;
        string audio;
        try
        {
            if (TagWriter.Snapshot(path) is not { } snapshot)
                return new TagWriteResult(TagWriteOutcome.FormatLeftOut);
            (tag, audio) = (snapshot, TagWriter.AudioDigest(path));
        }
        catch (UnsupportedTagFormatException e)
        {
            return new TagWriteResult(TagWriteOutcome.FormatLeftOut, e.Message);
        }
        catch (UnauthorizedAccessException)
        {
            return new TagWriteResult(TagWriteOutcome.CannotRead);
        }
        catch (IOException e)
        {
            return new TagWriteResult(TagWriter.IsInUse(e) ? TagWriteOutcome.InUse : TagWriteOutcome.CheckFailed, e.Message);
        }
        catch (InvalidDataException e)
        {
            return new TagWriteResult(TagWriteOutcome.CheckFailed, e.Message);
        }

        var kept = $"{track.Track.Id:N}-{operation.Steps.Count}.tag";
        steps.Create(undo.FileIn(userId, operation, kept), tag);
        var step = new TagStep
        {
            Path = path, Target = TagWriter.CopyNameFor(path), TrackId = track.Track.Id,
            Old = FileProof.Of(path), KeptTag = kept, AudioDigest = audio,
        };
        operation.Steps.Add(step);
        steps.Journal(userId, operation);
        var result = await RunSwap(userId, operation, step, copy => writer.WriteCopyAsync(path, copy, changes, expected, cancellationToken));
        if (!result.Ok)
        {
            operation.Steps.Remove(step);
            steps.Journal(userId, operation);
        }
        return result;
    }

    /// <summary>The written-down swap: its copy, the copy's proof, then the swap while the file is still as it was.</summary>
    private async Task<TagWriteResult> RunSwap(Guid userId, TagOperation operation, TagStep step, Func<string, Task<TagWriteResult>> makeCopy)
    {
        var made = await steps.Copy(() => makeCopy(step.Target));
        if (!made.Ok)
            return made;
        if (!step.Removes)
            step.New = FileProof.Of(step.Target, step.Image ? FileHash(step.Target) : TagHash(step.Target, step.Path));
        step.State = TagStepState.Ready;
        steps.Journal(userId, operation);
        StopIfAway(step.Path);
        if (step.Image ? !IsOldImage(step) : step.Old?.SameAs(step.Path) != true)
        {
            steps.Delete(step.Target);
            step.State = TagStepState.Planned;
            steps.Journal(userId, operation);
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        }
        try
        {
            if (step.Removes)
                steps.Delete(step.Path);
            else
                steps.Swap(step.Target, step.Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder away: the step and its copy stay written down, and the operation waits for it
            StopIfAway(step.Path);
            // Done all the same (it failed after the rename): written down as done, and the operation goes back
            if (step.Removes ? !File.Exists(step.Path) : step.New!.SameAs(step.Path) && !File.Exists(step.Target))
            {
                step.State = TagStepState.Done;
                steps.Journal(userId, operation);
                throw;
            }
            steps.Delete(step.Target);
            step.State = TagStepState.Planned;
            steps.Journal(userId, operation);
            return TagWriter.SwapFailed(e, step.Path);
        }
        step.State = TagStepState.Done;
        steps.Journal(userId, operation);
        return TagWriteResult.Written;
    }

    // MARK: A cover image in the album's folder

    /// <summary>A save's image step: a new image, one in place of the old, or the old one gone (no data). The old bytes are kept first.</summary>
    private async Task<TagWriteResult> SwapImage(Guid userId, TagOperation operation, string path, byte[]? data)
    {
        var old = File.Exists(path);
        var kept = old ? $"image-{Guid.NewGuid():N}" : null;
        if (kept != null)
            steps.Create(undo.FileIn(userId, operation, kept), await File.ReadAllBytesAsync(path));
        var step = new TagStep
        {
            Path = path, Target = TagWriter.CopyNameFor(path), Image = true, Removes = data == null, KeptTag = kept,
            Old = old ? FileProof.Of(path, FileHash(path)) : null,
        };
        operation.Steps.Add(step);
        steps.Journal(userId, operation);
        var result = await RunSwap(userId, operation, step, copy => ImageCopy(path, copy, data));
        if (!result.Ok)
        {
            operation.Steps.Remove(step);
            steps.Journal(userId, operation);
        }
        return result;
    }

    /// <summary>The image step the other way round, only while the image is exactly what the save left.</summary>
    private async Task<TagWriteResult> UndoImage(Guid userId, TagOperation operation, TagStep step)
    {
        StopIfAway(step.Path);
        var kept = step.KeptTag == null ? null : undo.FileIn(userId, operation, step.KeptTag);
        if (!IsOldImage(step) || (!step.Removes && !File.Exists(kept)))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        step.Target = TagWriter.CopyNameFor(step.Path);
        steps.Journal(userId, operation);
        var data = step.Removes ? null : await File.ReadAllBytesAsync(kept!);
        return await RunSwap(userId, operation, step, copy => ImageCopy(step.Path, copy, data));
    }

    /// <summary>The new image's copy next to it, read again and compared.</summary>
    private static async Task<TagWriteResult> ImageCopy(string path, string copy, byte[]? data)
    {
        if (data == null)
            return TagWriteResult.Written;
        try
        {
            await using (var file = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await file.WriteAsync(data);
                file.Flush(flushToDisk: true);
            }
            if (!System.OperatingSystem.IsWindows() && File.Exists(path))
                File.SetUnixFileMode(copy, File.GetUnixFileMode(path));
            if ((await File.ReadAllBytesAsync(copy)).AsSpan().SequenceEqual(data))
                return TagWriteResult.Written;
            File.Delete(copy);
            return new TagWriteResult(TagWriteOutcome.CheckFailed);
        }
        catch (IOException e) when (TagWriter.IsReadOnlyDrive(e))
        {
            return new TagWriteResult(TagWriteOutcome.ReadOnly, e.Message);
        }
        catch (UnauthorizedAccessException e)
        {
            return new TagWriteResult(TagWriteOutcome.NoAccess, e.Message);
        }
    }

    /// <summary>Whether the image is as before the step: the same file, or still none.</summary>
    private static bool IsOldImage(TagStep step) =>
        step.Old is { } old ? old.SameAs(step.Path) && FileHash(step.Path) == old.TagHash : !File.Exists(step.Path);

    private static string FileHash(string path) => CoverStore.Hash(File.ReadAllBytes(path));

    private Task<AudioFile?> AudioFileOf(Guid trackId, CancellationToken cancellationToken) =>
        context.Tracks.Where(t => t.Id == trackId).Select(t => t.AudioFile).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The SHA-256 of a file's whole tag as stored, or null for a type Coral doesn't write.</summary>
    private static string? TagHash(string path, string? typeOf = null) =>
        TagWriter.Snapshot(path, typeOf) is { } tag ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(tag)) : null;

    // MARK: Undo

    public const string ChangedSinceSave = "This file changed since.";

    /// <summary>
    /// Takes back the user's last save: an operation of its own, the save's done steps reversed, run like any other. A
    /// step whose file isn't what the save left is not run and stays, so Undo can be tried again; when every step is
    /// back, the store folder goes.
    /// </summary>
    public async Task<TagsSaveResultDto?> Undo(Guid userId, CancellationToken cancellationToken)
    {
        var undone = await queue.Run(ct => Guarded(userId, async () =>
        {
            if (undo.Last(userId) is not { } last)
                return null;
            var operation = last.IsUndo ? last : Reverse(userId, last);
            var albums = await AlbumsOf(operation.TrackIds());
            var results = await RunUndo(userId, operation, ct);
            return new UndoneDto(results, albums);
        }, ct));
        if (undone == null)
            return null;
        await refresh.Refresh(undone.Results.Select(r => r.TrackId).Where(id => id != Guid.Empty).Distinct().ToList(), CancellationToken.None);
        return new TagsSaveResultDto(undone.Results, undone.Results.Count(r => r.Outcome == FileOutcome.Saved), false)
            { AlbumMoves = await AlbumMoves(undone.Albums) };
    }

    private sealed record UndoneDto(List<FileResultDto> Results, Dictionary<Guid, Guid> Albums);

    // MARK: Running while Coral runs

    public const string NotDoneReason = "The last change is not done yet. Coral tries again.";
    public const string DamagedReason = "Coral cannot read its record of the last change.";
    public const string TakenBackReason = "The change could not be saved.";

    /// <summary>
    /// Every operation runs here. First the user's operation that isn't finished goes on or back, so nothing new starts
    /// on its files. A step that fails while Coral runs (the journal can't be written, a file is locked) gets the same
    /// recovery at once: the operation goes back completely, or stays unfinished and is tried again later.
    /// </summary>
    private async Task<T> Guarded<T>(Guid userId, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await RecoverUser(userId, cancellationToken);
        try
        {
            return await work();
        }
        catch (Exception e) when (e is not StepStopped and not ArgumentException and not TagEditException)
        {
            logger.LogError(e, "A tag editor change failed; Coral takes it back");
            // What the failed run changed in memory and never saved didn't happen: the recovery reads the database
            context.ChangeTracker.Clear();
            try
            {
                await RecoverUser(userId, cancellationToken);
            }
            catch (Exception again) when (again is not StepStopped)
            {
                logger.LogError(again, "Coral could not take the change back yet; it tries again later");
                throw new TagEditException(NotDoneReason, e);
            }
            throw new TagEditException(TakenBackReason, e);
        }
    }

    /// <summary>The user's operation that isn't finished goes on or back; one that can't yet stops everything new.</summary>
    /// <exception cref="TagEditException">It is still not done (a drive away), or its record can't be read.</exception>
    private async Task RecoverUser(Guid userId, CancellationToken cancellationToken)
    {
        TagOperation? operation;
        try
        {
            operation = undo.Read(userId);
        }
        catch (DamagedJournalException e)
        {
            throw new TagEditException(DamagedReason, e);
        }
        if (operation is not { Finished: false })
            return;
        await RecoverOne(userId, operation, cancellationToken);
        if (undo.Read(userId) is { Finished: false })
            throw new TagEditException(NotDoneReason);
    }

    /// <summary>The Undo of a save: its done steps in reverse order, each the other way round, in the save's folder.</summary>
    private TagOperation Reverse(Guid userId, TagOperation save)
    {
        var undone = new TagOperation(save.At, save.Folder) { IsUndo = true, Overrides = save.Overrides, Covers = save.Covers };
        foreach (var step in Enumerable.Reverse(save.Steps).Where(s => s.State == TagStepState.Done))
        {
            undone.Steps.Add(step.Renames ? step with { Path = step.Target, Target = step.Path, State = TagStepState.Planned } : new TagStep
            {
                Path = step.Path, Target = TagWriter.CopyNameFor(step.Path), TrackId = step.TrackId,
                Old = step.New, KeptTag = step.KeptTag, AudioDigest = step.AudioDigest,
                Image = step.Image, Removes = step.Image && step.Old == null,
            });
        }
        return undone;
    }

    private async Task<List<FileResultDto>> RunUndo(Guid userId, TagOperation operation, CancellationToken cancellationToken)
    {
        Open(userId, operation);
        var roots = await MusicFolders(cancellationToken);
        var results = new List<FileResultDto>();
        foreach (var step in operation.Steps.Where(s => s.State != TagStepState.Done))
        {
            // The record is Coral's own, but its paths are checked as if they weren't: in a music folder
            var result = roots.Any(root => LibraryPaths.IsInside(step.Path, root))
                ? step.Renames ? await UndoRename(userId, operation, step, roots)
                : step.Image ? await UndoImage(userId, operation, step) : await UndoSwap(userId, operation, step, cancellationToken)
                : new TagWriteResult(TagWriteOutcome.ChangedSince);
            if (step is { Renames: true, TrackId: null } && StaysUnsaid(step.Path, result))
                step.State = TagStepState.Done;
            // The count is the music: of the other files only one that stays is named
            if (step is { Renames: true, TrackId: null, State: TagStepState.Done })
                continue;
            var name = Path.GetFileName(step.Path);
            results.Add(new FileResultDto(step.TrackId ?? Guid.Empty, name, result.Ok ? FileOutcome.Saved : FileOutcome.NotSaved,
                result.Ok ? null : UndoReason(result), false));
        }

        await RemoveEmptied(operation.Steps.Where(s => s is { Renames: true, State: TagStepState.Done }).Select(s => FolderOf(s.Path)), [], roots);

        if (!operation.DatabaseUndone)
        {
            results.AddRange(await UndoDatabase(userId, operation, cancellationToken));
            operation.DatabaseUndone = true;
            steps.Journal(userId, operation);
        }
        Finish(userId, operation);
        // Every step back: nothing needs the kept tags any more
        if (operation.Steps.All(s => s.State == TagStepState.Done))
            undo.Clear(userId);
        return results;
    }

    /// <summary>A swap back to the kept tag, only while the file is exactly what the save wrote.</summary>
    private async Task<TagWriteResult> UndoSwap(Guid userId, TagOperation operation, TagStep step, CancellationToken cancellationToken)
    {
        StopIfAway(step.Path);
        if (step.TrackId is not { } trackId || (await AudioFileOf(trackId, cancellationToken))?.FilePath != step.Path || !File.Exists(step.Path)
            || step.KeptTag == null || !File.Exists(undo.FileIn(userId, operation, step.KeptTag)))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        byte[] kept;
        FileProof written;
        // Only the checks catch: a step that fails reaches the guard, and the Undo is recovered
        try
        {
            kept = await File.ReadAllBytesAsync(undo.FileIn(userId, operation, step.KeptTag), cancellationToken);
            // Already its old tag (the save never swapped it): nothing to do
            if (TagWriter.Snapshot(step.Path) is { } now && now.AsSpan().SequenceEqual(kept))
            {
                step.State = TagStepState.Done;
                steps.Journal(userId, operation);
                return TagWriteResult.Written;
            }
            if (step.Old is not { } old || !old.SameAs(step.Path) || TagHash(step.Path) != old.TagHash
                || TagWriter.AudioDigest(step.Path) != step.AudioDigest)
                return new TagWriteResult(TagWriteOutcome.ChangedSince);
            written = old;
        }
        catch (IOException e) when (TagWriter.IsInUse(e))
        {
            return new TagWriteResult(TagWriteOutcome.InUse);
        }
        catch (UnauthorizedAccessException)
        {
            return new TagWriteResult(TagWriteOutcome.CannotRead);
        }
        catch (Exception e) when (e is UnsupportedTagFormatException or InvalidDataException)
        {
            logger.LogWarning(e, "Coral could not undo the save of {Path}", step.Path);
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        }
        // A fresh copy name for each try
        step.Target = TagWriter.CopyNameFor(step.Path);
        steps.Journal(userId, operation);
        return await RunSwap(userId, operation, step,
            copy => writer.RestoreCopyAsync(step.Path, copy, kept, new FileStamp(written.Length, written.LastWriteUtc), cancellationToken));
    }

    /// <summary>
    /// The folder of a file is away (a drive, a NAS): never a file that "changed", so the operation stops and stays
    /// unfinished until the folder is back.
    /// </summary>
    private static void StopIfAway(string path)
    {
        if (!Directory.Exists(Path.GetDirectoryName(path)))
            throw new DirectoryNotFoundException($"The folder of {path} can't be reached");
    }

    private static string UndoReason(TagWriteResult result) => result.Outcome switch
    {
        TagWriteOutcome.InUse => InUseReason,
        TagWriteOutcome.NoAccess => NoAccessReason,
        TagWriteOutcome.CannotRead => CannotReadReason,
        TagWriteOutcome.DriveGone => DriveGoneReason,
        TagWriteOutcome.NameTaken => TakenReason(result.Detail),
        TagWriteOutcome.OtherDrive => OtherDriveReason,
        _ => ChangedSinceSave,
    };

    /// <summary>The database part of an Undo: Coral-only rows and the album's shown cover, as they were.</summary>
    private async Task<List<FileResultDto>> UndoDatabase(Guid userId, TagOperation operation, CancellationToken cancellationToken)
    {
        var results = new List<FileResultDto>();
        // Coral-only rows back as they were, in reverse order (a save can touch one row twice)
        foreach (var row in Enumerable.Reverse(operation.Overrides))
        {
            // Its music folder was removed since: there is no track to change
            if (!await context.Tracks.AnyAsync(t => t.Id == row.TrackId, cancellationToken))
                continue;
            var current = await context.TagOverrides.FirstOrDefaultAsync(o => o.TrackId == row.TrackId && o.Key == row.Key, cancellationToken);
            if (!row.Existed)
            {
                if (current != null)
                    context.TagOverrides.Remove(current);
                await steps.SaveDatabase(context, cancellationToken);
                continue;
            }
            if (current == null)
            {
                current = new TagOverride { TrackId = row.TrackId, Key = row.Key };
                context.TagOverrides.Add(current);
            }
            current.Value = row.Value;
            current.FileValue = row.FileValue;
            current.WritePending = row.WritePending;
            await steps.SaveDatabase(context, cancellationToken);
        }
        foreach (var cover in operation.Covers)
        {
            if (await AlbumRedirects.Resolve(context, cover.AlbumId, cancellationToken) is not { } albumId)
                continue;
            try
            {
                await artwork.Show(albumId, cover.File == null ? null : undo.FileIn(userId, operation, cover.File));
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                // Never a reason to keep the files from going back
                logger.LogWarning(e, "Coral could not show the old cover of album {Album} again", albumId);
            }
        }
        foreach (var id in operation.Overrides.Select(o => o.TrackId).Distinct().Where(id => operation.Steps.All(s => s.TrackId != id)))
            results.Add(new FileResultDto(id, "", FileOutcome.Saved, null, false));
        return results;
    }

    // MARK: Recovery

    /// <summary>
    /// At start, before any scan: every operation that isn't finished (a save or an Undo) is first
    /// matched with what is on the disk, then a save goes back and an Undo goes on, through the same steps, so a kill
    /// during this is recovered the next time.
    /// A swap whose file has the copy's proof is done, else its copy goes (Coral's own, named before it was made).
    /// </summary>
    public async Task Recover(CancellationToken cancellationToken)
    {
        foreach (var userId in undo.Damaged())
            logger.LogError("Coral cannot read its record of a change by user {User}; it keeps it, and that user's saves wait", userId);
        foreach (var (userId, operation) in undo.All().Where(r => !r.Record.Finished).ToList())
        {
            try
            {
                await RecoverOne(userId, operation, cancellationToken);
            }
            catch (Exception e) when (e is not StepStopped and not OperationCanceledException)
            {
                logger.LogError(e, "Coral could not finish a change of user {User} yet; it tries again later", userId);
            }
        }
        undo.Prune();
        await CoverStore.Prune(context, undo, cancellationToken);
    }

    /// <summary>
    /// One operation that isn't finished: matched with the disk, then a save goes back and an Undo goes on. While a
    /// folder of its files can't be reached (a drive away, a server that starts before its NAS), it stays unfinished and
    /// nothing is marked done.
    /// </summary>
    private async Task RecoverOne(Guid userId, TagOperation operation, CancellationToken cancellationToken)
    {
        var roots = await MusicFolders(cancellationToken);
        foreach (var step in operation.Steps)
        {
            if (step.Renames ? await ReachableRename(step, roots) : Reachable(step, roots))
                continue;
            logger.LogWarning("The folder of {Path} can't be reached; Coral finishes the change when it is back", step.Path);
            return;
        }
        foreach (var step in operation.Steps.Where(s => s.State != TagStepState.Done))
        {
            if (step.Renames)
                await RecoverRename(userId, operation, step);
            else
                RecoverSwap(userId, operation, step);
        }
        // A save cut off goes back, through its Undo; an Undo cut off goes on. Either way every file ends as it was
        await RunUndo(userId, operation.IsUndo ? operation : Reverse(userId, operation), cancellationToken);
        // A folder made for a file that never got there
        await RemoveEmptied([], operation.Steps.Where(s => s.Renames).SelectMany(s => new[] { FolderOf(s.Path), FolderOf(s.Target) }), roots);
    }

    /// <summary>
    /// Whether a rename can be recovered now. The file first: at one of its two ends, nothing is away, and an old folder
    /// that its last file left is empty as it should be. A file at neither end is gone, unless one of the folders is away.
    /// </summary>
    private async Task<bool> ReachableRename(TagStep step, List<string> roots)
    {
        if (RootOf(step.Path, roots) is not { } root || !Directory.Exists(root))
            return false;
        if (step.Old is { } file && (IsAt(step.Path, file) || (Listed(step.Target, step.Path) is { } target && file.SameAs(target))))
            return true;
        return !await IsAway(step.Path, root) && !await IsAway(step.Target, root);
    }

    /// <summary>Whether a step's file can be reached: its music folder and its own folder are there.</summary>
    private static bool Reachable(TagStep step, List<string> roots) =>
        Directory.Exists(Path.GetDirectoryName(step.Path))
        && roots.Any(root => Directory.Exists(root) && LibraryPaths.IsInside(step.Path, root));

    private void RecoverSwap(Guid userId, TagOperation operation, TagStep step)
    {
        if (step.Removes ? !File.Exists(step.Path)
            : step.Image ? step.New?.SameAs(step.Path) == true && FileHash(step.Path) == step.New.TagHash
            : step.New is { } copy && copy.SameAs(step.Path) && SafeTagHash(step.Path) == copy.TagHash)
            step.State = TagStepState.Done;
        else
        {
            if (TagWriter.IsTempFile(step.Target) && File.Exists(step.Target))
                steps.Delete(step.Target);
            step.State = TagStepState.Planned;
        }
        steps.Journal(userId, operation);
    }

    private static string? SafeTagHash(string path)
    {
        try
        {
            return File.Exists(path) ? TagHash(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UnsupportedTagFormatException or InvalidDataException)
        {
            return null;
        }
    }
}
