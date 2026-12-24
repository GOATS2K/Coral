using Coral.Database.Models;
using Coral.Dto.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Tagging;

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
        if (!File.Exists(step.Path) || (step.Old is { } old && !old.SameAs(step.Path)))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        if (File.Exists(step.Target) && !caseOnly)
            return new TagWriteResult(TagWriteOutcome.NameTaken);
        try
        {
            var folder = Path.GetDirectoryName(step.Target)!;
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
        if (step.TrackId is { } trackId && await AudioFileOf(trackId, cancellationToken) is { } file)
        {
            // The track's path moves with its file, one file at a time: ids, playlists and plays never wait for the end
            file.FilePath = step.Target;
            await steps.SaveDatabase(context, cancellationToken);
        }
        step.State = TagStepState.Done;
        steps.Journal(userId, operation);
        return TagWriteResult.Written;
    }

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
        var last = undo.Last(userId);
        if (last == null)
            return null;
        var operation = last.IsUndo ? last : Reverse(userId, last);
        var albums = await AlbumsOf(operation.TrackIds());
        var results = await queue.Run(ct => RunUndo(userId, operation, ct));
        await refresh.Refresh(results.Select(r => r.TrackId).Where(id => id != Guid.Empty).Distinct().ToList(), CancellationToken.None);
        return new TagsSaveResultDto(results, results.Count(r => r.Outcome == FileOutcome.Saved), false) { AlbumMoves = await AlbumMoves(albums) };
    }

    /// <summary>The Undo of a save: its done steps in reverse order, each the other way round, in the save's folder.</summary>
    private TagOperation Reverse(Guid userId, TagOperation save)
    {
        var undone = new TagOperation(save.Kind, save.At, save.Folder)
        {
            IsUndo = true, Overrides = save.Overrides, Artworks = save.Artworks, PendingRenames = save.PendingRenames,
            CreatedFolders = save.CreatedFolders,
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
        }
        foreach (var folder in Enumerable.Reverse(operation.CreatedFolders))
            RemoveIfEmpty(folder);
        foreach (var folder in operation.Steps.Where(s => s.State == TagStepState.Done && s.Kind == TagStepKind.Move)
                     .Select(s => Path.GetDirectoryName(s.Path)!).Distinct())
            RemoveIfEmpty(folder);
        Finish(userId, operation);
        // Every step back: nothing needs the kept tags and images any more
        if (operation.Steps.All(s => s.State == TagStepState.Done))
            undo.Clear(userId);
        return results;
    }

    /// <summary>A swap back to the kept tag, only while the file is exactly what the save wrote.</summary>
    private async Task<TagWriteResult> UndoSwap(Guid userId, TagOperation operation, TagStep step, CancellationToken cancellationToken)
    {
        if (step.TrackId is not { } trackId || (await AudioFileOf(trackId, cancellationToken))?.FilePath != step.Path || !File.Exists(step.Path)
            || step.KeptTag == null || !File.Exists(undo.FileIn(userId, operation, step.KeptTag)))
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        try
        {
            var kept = await File.ReadAllBytesAsync(undo.FileIn(userId, operation, step.KeptTag), cancellationToken);
            // Already its old tag (the save never swapped it): nothing to do
            if (TagWriter.Snapshot(step.Path) is { } now && now.AsSpan().SequenceEqual(kept))
            {
                step.State = TagStepState.Done;
                steps.Journal(userId, operation);
                return TagWriteResult.Written;
            }
            if (step.Old is not { } written || !written.SameAs(step.Path) || TagHash(step.Path) != written.TagHash
                || TagWriter.AudioDigest(step.Path) != step.AudioDigest)
                return new TagWriteResult(TagWriteOutcome.ChangedSince);
            // A fresh copy name for each try
            step.Target = TagWriter.CopyNameFor(step.Path);
            steps.Journal(userId, operation);
            return await RunSwap(userId, operation, step,
                copy => writer.RestoreCopyAsync(step.Path, copy, kept, new FileStamp(written.Length, written.LastWriteUtc), cancellationToken));
        }
        catch (IOException e) when (TagWriter.IsInUse(e))
        {
            return new TagWriteResult(TagWriteOutcome.InUse);
        }
        catch (UnauthorizedAccessException)
        {
            return new TagWriteResult(TagWriteOutcome.CannotRead);
        }
        catch (Exception e) when (e is IOException or UnsupportedTagFormatException or InvalidDataException)
        {
            logger.LogWarning(e, "Coral could not undo the save of {Path}", step.Path);
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        }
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
                await context.SaveChangesAsync(cancellationToken);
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
            await context.SaveChangesAsync(cancellationToken);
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
        foreach (var (userId, operation) in undo.All().Where(r => !r.Record.Finished).ToList())
        {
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
        undo.Prune();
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
