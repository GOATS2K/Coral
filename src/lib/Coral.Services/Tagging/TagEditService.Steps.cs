using Coral.Database.Models;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Tagging;

/// <summary>A change that isn't done: taken back, or still unfinished and tried again later. Its message is for the user.</summary>
public sealed class TagEditException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Every change to a file runs here, as steps of an operation (<see cref="TagOperation"/>): written down first, then
/// done (<see cref="TagSteps"/>). Saves, covers, renames and their Undo use the same two steps, and a start recovers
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
            Kind = TagStepKind.Swap, Path = path, Target = TagWriter.CopyNameFor(path), TrackId = track.Track.Id,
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
        step.New = FileProof.Of(step.Target, TagHash(step.Target, step.Path));
        step.State = TagStepState.Ready;
        steps.Journal(userId, operation);
        StopIfAway(step.Path);
        if (step.Old is not { } old || !old.SameAs(step.Path))
        {
            steps.Delete(step.Target);
            step.State = TagStepState.Planned;
            steps.Journal(userId, operation);
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        }
        try
        {
            steps.Swap(step.Target, step.Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder away: the step and its copy stay written down, and the operation waits for it
            StopIfAway(step.Path);
            // Done all the same (it failed after the rename): written down as done, and the operation goes back
            if (step.New.SameAs(step.Path) && !File.Exists(step.Target))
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

    /// <summary>
    /// A move, written down before (with the file's size and time): the folder it needs, the move, then the track's
    /// path in the database, before any other file moves. Never over another file, and only the file that was planned.
    /// </summary>
    private async Task<TagWriteResult> RunMove(Guid userId, TagOperation operation, TagStep step, CancellationToken cancellationToken)
    {
        var caseOnly = RenamePlanner.PathComparer.Equals(step.Path, step.Target);
        if (!undo.Contains(step.Path))
            StopIfAway(step.Path);
        if (!File.Exists(step.Path) || (step.Old is { } old && !old.SameAs(step.Path)))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        if (File.Exists(step.Target) && !caseOnly)
            return new TagWriteResult(TagWriteOutcome.NameTaken);
        try
        {
            var folder = Path.GetDirectoryName(step.Target)!;
            // Going back, a missing folder is one the operation removed itself, or it is away (never made anew)
            if (!Directory.Exists(folder) && operation.IsUndo && !operation.RemovedFolders.Contains(folder) && !undo.Contains(step.Target))
                throw new DirectoryNotFoundException($"The folder of {step.Target} can't be reached");
            if (!Directory.Exists(folder))
            {
                // Each folder made, from the top, written down first, so Undo removes them when they are empty again
                for (var f = folder; f != null && !Directory.Exists(f); f = Path.GetDirectoryName(f))
                    operation.CreatedFolders.Insert(operation.CreatedFolders.Count, f);
                steps.Journal(userId, operation);
                steps.CreateFolder(folder);
            }
            steps.Move(step.Path, step.Target);
        }
        catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && Moved(step))
        {
            // It failed after the move: the track's path follows its file all the same, and the operation goes back
            await FollowFile(userId, operation, step, cancellationToken);
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return new TagWriteResult(TagWriteOutcome.NoAccess);
        }
        catch (IOException e)
        {
            if (!Directory.Exists(Path.GetDirectoryName(step.Path)))
                return new TagWriteResult(TagWriteOutcome.DriveGone);
            if (TagWriter.IsInUse(e))
                return new TagWriteResult(TagWriteOutcome.InUse);
            if (File.Exists(step.Target))
                return new TagWriteResult(TagWriteOutcome.NameTaken);
            logger.LogWarning(e, "Coral could not move {From} to {To}", step.Path, step.Target);
            return new TagWriteResult(TagWriteOutcome.CheckFailed, e.Message);
        }
        await FollowFile(userId, operation, step, cancellationToken);
        return TagWriteResult.Written;
    }

    /// <summary>The file is at the move's end: its track's path follows it, then the step is written down as done.</summary>
    private async Task FollowFile(Guid userId, TagOperation operation, TagStep step, CancellationToken cancellationToken)
    {
        if (step.TrackId is { } trackId && await AudioFileOf(trackId, cancellationToken) is { } file && file.FilePath != step.Target)
        {
            // The track's path moves with its file, one file at a time: ids, playlists and plays never wait for the end
            file.FilePath = step.Target;
            await steps.SaveDatabase(context, cancellationToken);
        }
        step.State = TagStepState.Done;
        steps.Journal(userId, operation);
    }

    /// <summary>Whether a move happened: the file is at its end and gone from its start (one that only changes case too).</summary>
    private static bool Moved(TagStep step) => WhereIs(step) is { AtFrom: false, AtTo: true };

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
        var undone = new TagOperation(save.Kind, save.At, save.Folder)
        {
            IsUndo = true, Overrides = save.Overrides, Artworks = save.Artworks, PendingRenames = save.PendingRenames,
            CreatedFolders = save.CreatedFolders, RemovedFolders = save.RemovedFolders,
        };
        foreach (var step in Enumerable.Reverse(save.Steps).Where(s => s.State == TagStepState.Done))
        {
            undone.Steps.Add(step.Kind == TagStepKind.Swap
                ? new TagStep
                {
                    Kind = TagStepKind.Swap, Path = step.Path, Target = TagWriter.CopyNameFor(step.Path), TrackId = step.TrackId,
                    Old = step.New, KeptTag = step.KeptTag, AudioDigest = step.AudioDigest,
                }
                : new TagStep
                {
                    // A new cover that came from its copy goes into the store; any other file back to its old name
                    Kind = TagStepKind.Move, Path = step.Target, TrackId = step.TrackId, Old = step.New, New = step.New,
                    Target = TagWriter.IsTempFile(step.Path)
                        ? undo.FileIn(userId, undone, $"undone-{undone.Steps.Count}{Path.GetExtension(step.Target)}")
                        : step.Path,
                });
        }
        return undone;
    }

    private async Task<List<FileResultDto>> RunUndo(Guid userId, TagOperation operation, CancellationToken cancellationToken)
    {
        Open(userId, operation);
        var roots = await context.MusicLibraries.Select(l => l.LibraryPath).ToListAsync(cancellationToken);
        // The record is Coral's own, but its paths are checked as if they weren't: in a music folder or in the store
        bool Allowed(string path) => undo.Contains(path) || roots.Any(root => RenamePlanner.IsInside(path, root));
        var results = new List<FileResultDto>();
        foreach (var step in operation.Steps.Where(s => s.State != TagStepState.Done))
        {
            var result = !Allowed(step.Path) || !Allowed(step.Target) ? new TagWriteResult(TagWriteOutcome.ChangedSince)
                : step.Kind == TagStepKind.Swap ? await UndoSwap(userId, operation, step, cancellationToken)
                : await RunMove(userId, operation, step, cancellationToken);
            var name = Path.GetFileName(step.Kind == TagStepKind.Move ? step.Target : step.Path);
            results.Add(new FileResultDto(step.TrackId ?? Guid.Empty, name, result.Ok ? FileOutcome.Saved : FileOutcome.NotSaved,
                result.Ok ? null : UndoReason(result), false));
        }

        if (!operation.DatabaseUndone)
        {
            results.AddRange(await UndoDatabase(operation, cancellationToken));
            operation.DatabaseUndone = true;
            steps.Journal(userId, operation);
        }
        foreach (var folder in Enumerable.Reverse(operation.CreatedFolders))
            RemoveIfEmpty(folder, userId, operation);
        foreach (var folder in operation.Steps.Where(s => s.State == TagStepState.Done && s.Kind == TagStepKind.Move)
                     .Select(s => Path.GetDirectoryName(s.Path)!).Distinct())
            RemoveIfEmpty(folder, userId, operation);
        Finish(userId, operation);
        // Every step back: nothing needs the kept tags and images any more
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
        TagWriteOutcome.NameTaken => SameNameReason,
        _ => ChangedSinceSave,
    };

    /// <summary>The database part of an Undo: Coral-only rows, covers in Coral and waiting renames, as they were.</summary>
    private async Task<List<FileResultDto>> UndoDatabase(TagOperation operation, CancellationToken cancellationToken)
    {
        var results = new List<FileResultDto>();
        if (operation.PendingRenames.Count > 0)
        {
            // A rename that still waits is dropped: the file keeps its name
            await context.PendingRenames.Where(r => operation.PendingRenames.Contains(r.TrackId)).ExecuteDeleteAsync(cancellationToken);
            results.AddRange(operation.PendingRenames.Select(id => new FileResultDto(id, "", FileOutcome.Saved, null, false)));
        }
        // Coral-only rows back as they were, in reverse order (a save can touch one row twice)
        foreach (var row in Enumerable.Reverse(operation.Overrides))
        {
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
        foreach (var id in operation.Overrides.Select(o => o.TrackId).Distinct().Where(id => operation.Steps.All(s => s.TrackId != id)))
            results.Add(new FileResultDto(id, "", FileOutcome.Saved, null, false));
        await UndoArtworks(operation, cancellationToken);
        return results;
    }

    // MARK: Recovery

    /// <summary>
    /// At start, before any scan: every operation that isn't finished (a save, a rename, a cover or an Undo) is first
    /// matched with what is on the disk, then a save goes back and an Undo goes on, through the same steps, so a kill
    /// during this is recovered the next time.
    /// A swap whose file has the copy's proof is done, else its copy goes (Coral's own, named before it was made). A
    /// move points the track at the end that holds the moved file (its size and time); with no proof, or both ends
    /// taken, the track and both files stay. A new cover's copy that never moved goes.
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
    }

    /// <summary>
    /// One operation that isn't finished: matched with the disk, then a save goes back and an Undo goes on. While a
    /// folder of its files can't be reached (a drive away, a server that starts before its NAS), it stays unfinished:
    /// nothing is marked done, and no track's path changes.
    /// </summary>
    private async Task RecoverOne(Guid userId, TagOperation operation, CancellationToken cancellationToken)
    {
        var roots = await context.MusicLibraries.Select(l => l.LibraryPath).ToListAsync(cancellationToken);
        if (operation.Steps.FirstOrDefault(s => !Reachable(operation, s, roots)) is { } away)
        {
            logger.LogWarning("The folder of {Path} can't be reached; Coral finishes the change when it is back", away.Path);
            return;
        }
        foreach (var step in operation.Steps.Where(s => s.State != TagStepState.Done))
        {
            if (step.Kind == TagStepKind.Swap)
                RecoverSwap(userId, operation, step);
            else
                await RecoverMove(userId, operation, step, cancellationToken);
        }
        // A save cut off goes back, through its Undo; an Undo cut off goes on. Either way every file ends as it was
        await RunUndo(userId, operation.IsUndo ? operation : Reverse(userId, operation), cancellationToken);
    }

    /// <summary>
    /// Whether the folder a step's file is in now can be reached: its music folder is there, and so is the folder (or
    /// the operation removed it itself). The store is Coral's own and always there.
    /// </summary>
    private bool Reachable(TagOperation operation, TagStep step, List<string> roots)
    {
        var path = step.Kind == TagStepKind.Move && step.State == TagStepState.Done ? step.Target : step.Path;
        if (undo.Contains(path))
            return true;
        var folder = Path.GetDirectoryName(path)!;
        var root = roots.Where(r => RenamePlanner.IsInside(path, r)).OrderByDescending(r => r.Length).FirstOrDefault();
        return root != null && Directory.Exists(root)
               && (Directory.Exists(folder) || operation.RemovedFolders.Contains(folder) || operation.CreatedFolders.Contains(folder));
    }

    private void RecoverSwap(Guid userId, TagOperation operation, TagStep step)
    {
        if (step.New is { } copy && copy.SameAs(step.Path) && SafeTagHash(step.Path) == copy.TagHash)
            step.State = TagStepState.Done;
        else
        {
            if (TagWriter.IsTempFile(step.Target) && File.Exists(step.Target))
                steps.Delete(step.Target);
            step.State = TagStepState.Planned;
        }
        steps.Journal(userId, operation);
    }

    private async Task RecoverMove(Guid userId, TagOperation operation, TagStep step, CancellationToken cancellationToken)
    {
        var (atFrom, atTo) = WhereIs(step);
        // Only a file with the step's proof is the moved one: never a file at an old name taken again
        var proof = step.New ?? step.Old;
        var toMine = atTo && proof != null && proof.SameAs(step.Target);
        var fromMine = atFrom && proof != null && proof.SameAs(step.Path);
        if (TagWriter.IsTempFile(step.Path))
        {
            // A new cover from its copy: moved into place, or its copy (Coral's own, named before it was made) goes
            if (toMine && !atFrom)
                step.State = TagStepState.Done;
            else if (atFrom)
                steps.Delete(step.Path);
            steps.Journal(userId, operation);
            return;
        }
        var now = toMine && !fromMine ? step.Target : fromMine && !toMine ? step.Path : null;
        if (now == null)
        {
            if (atFrom || atTo)
                logger.LogWarning("Coral can't tell which of {From} and {To} is the file it moved; it leaves both", step.Path, step.Target);
            return;
        }
        if (step.TrackId is { } trackId && await AudioFileOf(trackId, cancellationToken) is { } file
            && file.FilePath != now && (file.FilePath == step.Path || file.FilePath == step.Target))
        {
            logger.LogInformation("An operation was cut off; {Path} is where the file is", now);
            file.FilePath = now;
            await steps.SaveDatabase(context, cancellationToken);
        }
        step.State = now == step.Target ? TagStepState.Done : TagStepState.Planned;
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

    /// <summary>Which end of a move has the file. A name that only changes its case is told by the name on disk.</summary>
    private static (bool AtFrom, bool AtTo) WhereIs(TagStep step)
    {
        if (!RenamePlanner.PathComparer.Equals(step.Path, step.Target) || string.Equals(step.Path, step.Target, StringComparison.Ordinal))
            return (File.Exists(step.Path), File.Exists(step.Target));
        var folder = Path.GetDirectoryName(step.Target)!;
        var name = Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles().FirstOrDefault(f => RenamePlanner.PathComparer.Equals(f.Name, Path.GetFileName(step.Target)))?.Name
            : null;
        if (name == null)
            return (false, false);
        var atTo = name == Path.GetFileName(step.Target);
        return (!atTo, atTo);
    }
}
