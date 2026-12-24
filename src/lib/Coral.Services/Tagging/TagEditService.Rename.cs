using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Tagging;

public partial class TagEditService
{
    private RenamePlan Plan(string template, List<EditedTrack> tracks) =>
        RenamePlanner.Plan(template, tracks.Select(t => new RenameSource(t.Track.Id, t.Path, t.LibraryRoot, t.Shown())).ToList());

    public async Task<RenamePreviewDto> PreviewRename(RenameRequestDto request, CancellationToken cancellationToken)
    {
        var tracks = await Load(request.TrackIds, cancellationToken);
        var plan = Plan(request.Template, tracks);
        var cue = plan.Results.Where(r => r.Changes).Select(r => Path.GetDirectoryName(r.From)!).Distinct()
            .Any(folder => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.cue").Any());
        return new RenamePreviewDto(plan.Results.Select(Item).ToList(), plan.Error, plan.Count, CoverMoves(plan).Count > 0, cue);
    }

    private static RenameItemDto Item(RenameResult r) =>
        new(r.TrackId, r.Now, r.Name, r.Folder, r.Blocked, r.Needs.ToList(), r.Moves, r.Changes);

    /// <summary>
    /// The folders whose cover image moves along: every audio file in the folder moves, all to one new folder.
    /// Other files (cue, log, nfo) stay.
    /// </summary>
    private static Dictionary<string, string> CoverMoves(RenamePlan plan)
    {
        var moves = new Dictionary<string, string>();
        if (plan.Error != null)
            return moves;
        foreach (var group in plan.Results.Where(r => r.Moves).GroupBy(r => Path.GetDirectoryName(r.From)!))
        {
            var targets = group.Select(r => Path.GetDirectoryName(r.Target)!).Distinct().ToList();
            var audio = Directory.Exists(group.Key) ? Directory.EnumerateFiles(group.Key).Where(DirectoryScanner.IsAudioPath).Count() : 0;
            if (targets.Count == 1 && audio == group.Count() && AlbumArtworkSource.FolderImage(group.Key) is { } image)
                moves[image] = Path.Combine(targets[0], Path.GetFileName(image));
        }
        return moves;
    }

    /// <summary>
    /// Renames (and moves) files after a template. A file a device has open is renamed at once on Linux and macOS,
    /// where an open file can be renamed; on Windows, and for a file another app holds, it waits and counts as renamed.
    /// </summary>
    public async Task<TagsSaveResultDto> Rename(Guid userId, RenameRequestDto request, CancellationToken cancellationToken)
    {
        await RememberTemplate(userId, request.Template, rename: true, cancellationToken);
        try
        {
            var result = await queue.Run(ct => RenameFiles(userId, request, ct));
            await refresh.Refresh(result.Results.Where(r => r.Outcome == FileOutcome.Saved).Select(r => r.TrackId).ToList(), CancellationToken.None);
            return result;
        }
        finally
        {
            _progress.Done(userId);
        }
    }

    private async Task<TagsSaveResultDto> RenameFiles(Guid userId, RenameRequestDto request, CancellationToken cancellationToken)
    {
        var tracks = await Load(request.TrackIds, cancellationToken);
        var plan = Plan(request.Template, tracks);
        if (plan.Error != null)
            throw new ArgumentException(plan.Error);

        // Written down before the first move: a rename cut off is finished or taken back at the next start (Recover)
        var record = undo.Begin(userId, "rename");
        foreach (var r in plan.Results.Where(r => r.Changes))
            record.Moves.Add(new UndoMove(r.TrackId, r.From, r.Target));
        undo.Save(userId, record);
        var results = new List<FileResultDto>();
        var covers = CoverMoves(plan);
        var moving = plan.Results.Where(r => r.Changes).ToList();
        foreach (var r in moving)
        {
            _progress.Set(userId, SaveKind.Rename, results.Count, moving.Count);
            var track = tracks.First(t => t.Track.Id == r.TrackId);
            var name = Path.GetFileName(track.Path);
            if (!RenamePlanner.IsInside(r.Target, track.LibraryRoot))
            {
                results.Add(new FileResultDto(r.TrackId, name, FileOutcome.NotSaved, CheckReason, false));
                continue;
            }
            if (OperatingSystem.IsWindows() && playing.IsPlaying(r.TrackId))
            {
                await WaitRename(r.TrackId, r.Target, record, cancellationToken);
                results.Add(new FileResultDto(r.TrackId, name, FileOutcome.Waiting, null, false));
                continue;
            }
            var moved = Move(track.Path, r.Target, record);
            if (moved == TagWriteOutcome.InUse)
            {
                await WaitRename(r.TrackId, r.Target, record, cancellationToken);
                results.Add(new FileResultDto(r.TrackId, name, FileOutcome.Waiting, null, false));
                continue;
            }
            if (moved != TagWriteOutcome.Written)
            {
                results.Add(new FileResultDto(r.TrackId, name, FileOutcome.NotSaved,
                    moved == TagWriteOutcome.ChangedSince ? SameNameReason : Reason(moved), false));
                continue;
            }
            if (StopAt?.Invoke("moved") == true)
                throw new OperationCanceledException("stopped");
            // The track keeps its id: plays, favourites, playlists and analysis stay
            track.Track.AudioFile.FilePath = r.Target;
            await context.SaveChangesAsync(cancellationToken);
            undo.Save(userId, record);
            if (StopAt?.Invoke("saved") == true)
                throw new OperationCanceledException("stopped");
            results.Add(new FileResultDto(r.TrackId, name, FileOutcome.Saved, null, false));
        }

        // The cover image follows when the whole album's folder moved; then the old folder goes if nothing is left
        foreach (var (image, target) in covers)
        {
            var folder = Path.GetDirectoryName(image)!;
            if (Directory.EnumerateFiles(folder).Any(DirectoryScanner.IsAudioPath))
                continue;
            Move(image, target, record);
            undo.Save(userId, record);
        }
        foreach (var folder in record.Moves.Select(m => Path.GetDirectoryName(m.From)!).Distinct())
            RemoveIfEmpty(folder);

        undo.Save(userId, record);
        var saved = results.Count(r => r.Outcome != FileOutcome.NotSaved);
        return new TagsSaveResultDto(results, saved, saved > 0);
    }

    /// <summary>Moves a file, never over another one; the folders it needs are made and remembered.</summary>
    private TagWriteOutcome Move(string from, string to, UndoRecord record)
    {
        try
        {
            var folder = Path.GetDirectoryName(to)!;
            if (!Directory.Exists(folder))
            {
                // Each folder made, from the top, so undo removes them if they are empty again
                var made = new List<string>();
                for (var f = folder; f != null && !Directory.Exists(f); f = Path.GetDirectoryName(f))
                    made.Insert(0, f);
                Directory.CreateDirectory(folder);
                record.CreatedFolders.AddRange(made);
            }
            own.Add(from, to, Path.GetDirectoryName(from)!, folder);
            var caseOnly = RenamePlanner.PathComparer.Equals(from, to);
            if (File.Exists(to) && !caseOnly)
                return TagWriteOutcome.ChangedSince;
            File.Move(from, to, overwrite: false);
            if (record.Moves.FirstOrDefault(m => m.From == from && m.To == to && !m.Done) is { } planned)
                planned.Done = true;
            else
                record.Moves.Add(new UndoMove(null, from, to) { Done = true });
            return TagWriteOutcome.Written;
        }
        catch (UnauthorizedAccessException)
        {
            return TagWriteOutcome.ReadOnly;
        }
        catch (IOException e)
        {
            if (!Directory.Exists(Path.GetDirectoryName(from)))
                return TagWriteOutcome.DriveGone;
            if (OperatingSystem.IsWindows() && (e.HResult & 0xFFFF) is 32 or 33)
                return TagWriteOutcome.InUse;
            if (File.Exists(to))
                return TagWriteOutcome.ChangedSince;
            logger.LogWarning(e, "Coral could not move {From} to {To}", from, to);
            return TagWriteOutcome.CheckFailed;
        }
    }

    private void RemoveIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                own.Add(folder);
                Directory.Delete(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(e, "Kept the folder {Folder}", folder);
        }
    }

    private async Task WaitRename(Guid trackId, string target, UndoRecord record, CancellationToken cancellationToken)
    {
        record.PendingRenames.Add(trackId);
        var row = await context.PendingRenames.FirstOrDefaultAsync(r => r.TrackId == trackId, cancellationToken);
        if (row == null)
            context.PendingRenames.Add(new Database.Models.PendingRename { TrackId = trackId, TargetPath = target });
        else
            row.TargetPath = target;
        await context.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<Guid>> RenameWaiting(List<Guid> trackIds, CancellationToken cancellationToken)
    {
        var done = new List<Guid>();
        if (trackIds.Count == 0)
            return done;
        var rows = await context.PendingRenames.Include(r => r.Track).ThenInclude(t => t.AudioFile).ThenInclude(f => f.Library)
            .Where(r => trackIds.Contains(r.TrackId)).ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            var file = row.Track.AudioFile;
            if (!RenamePlanner.IsInside(row.TargetPath, file.Library.LibraryPath))
            {
                context.PendingRenames.Remove(row);
                continue;
            }
            // The save that planned this move gets it as done, with the folders it made, so its Undo moves it back
            var owner = undo.All().FirstOrDefault(r => r.Record.Moves.Any(m => m.TrackId == row.TrackId && !m.Done
                && m.From == file.FilePath && m.To == row.TargetPath));
            var moved = Move(file.FilePath, row.TargetPath, owner.Record ?? Scratch("rename"));
            if (moved == TagWriteOutcome.InUse)
                continue;
            if (owner.Record is { } record)
            {
                if (moved == TagWriteOutcome.Written)
                    record.PendingRenames.Remove(row.TrackId);
                undo.Save(owner.UserId, record);
            }
            if (moved == TagWriteOutcome.Written)
            {
                RemoveIfEmpty(Path.GetDirectoryName(file.FilePath)!);
                file.FilePath = row.TargetPath;
                done.Add(row.TrackId);
            }
            else
                logger.LogWarning("Coral could not rename {Path} as it waited to ({Outcome})", file.FilePath, moved);
            context.PendingRenames.Remove(row);
        }
        return done;
    }

    /// <summary>Tests: returns true to stop a rename at a step ("moved", "saved") as a crash would.</summary>
    internal Func<string, bool>? StopAt { get; set; }

    /// <summary>
    /// At start, before any scan: a rename a crash cut off is finished or taken back, file by file, by where the file
    /// is. A file found at its new path gets that path in the library; one still at its old path keeps it. So the
    /// track keeps its id, plays and playlists, and the save's Undo knows what was moved.
    /// </summary>
    public async Task Recover(CancellationToken cancellationToken)
    {
        foreach (var (userId, record) in undo.All().ToList())
        {
            var changed = false;
            foreach (var move in record.Moves)
            {
                var libraryPath = move.TrackId is { } id
                    ? await context.Tracks.Where(t => t.Id == id).Select(t => t.AudioFile.FilePath).FirstOrDefaultAsync(cancellationToken)
                    : null;
                var (atFrom, atTo) = WhereIs(move, libraryPath);
                if (atTo && !atFrom && !move.Done)
                {
                    move.Done = true;
                    changed = true;
                }
                else if (atFrom && !atTo && move.Done)
                {
                    move.Done = false;
                    changed = true;
                }
                if (move.TrackId is not { } trackId)
                    continue;
                var file = await context.Tracks.Where(t => t.Id == trackId).Select(t => t.AudioFile).FirstOrDefaultAsync(cancellationToken);
                var now = atTo && !atFrom ? move.To : atFrom && !atTo ? move.From : null;
                if (file != null && now != null && file.FilePath != now && (file.FilePath == move.From || file.FilePath == move.To))
                {
                    logger.LogInformation("A rename was cut off; {Path} is where the file is", now);
                    file.FilePath = now;
                }
            }
            await context.SaveChangesAsync(cancellationToken);
            if (changed)
                undo.Save(userId, record);
        }
        undo.Prune();
    }

    /// <summary>
    /// Where a moved file is after a crash. The place is enough, with no hash: a move never overwrites, and a move in
    /// one drive is one rename, so the file is at one end. A name that only changes its case is told by the name on
    /// disk. A move between drives (a folder on another mount) copies, then deletes, so both ends can be there: the end
    /// the library has is whole (its path is saved only after a move), and the other end is a copy. An equal copy is
    /// removed; one that differs was cut off and is set aside under a hidden name the scan skips, never deleted.
    /// </summary>
    private (bool AtFrom, bool AtTo) WhereIs(UndoMove move, string? libraryPath)
    {
        if (RenamePlanner.PathComparer.Equals(move.From, move.To) && !string.Equals(move.From, move.To, StringComparison.Ordinal))
        {
            var folder = Path.GetDirectoryName(move.To)!;
            var name = Directory.Exists(folder)
                ? new DirectoryInfo(folder).EnumerateFiles().FirstOrDefault(f => RenamePlanner.PathComparer.Equals(f.Name, Path.GetFileName(move.To)))?.Name
                : null;
            if (name == null)
                return (false, false);
            var atTo = name == Path.GetFileName(move.To);
            return (!atTo, atTo);
        }
        var to = File.Exists(move.To);
        var from = File.Exists(move.From);
        if (!(to && from))
            return (from, to);
        // Both ends: keep the one the library has (for a cover image, which has no track, the old one)
        var keepTo = libraryPath == move.To;
        var copy = keepTo ? move.From : move.To;
        try
        {
            if (SameBytes(move.From, move.To))
                File.Delete(copy);
            else
                File.Move(copy, Path.Combine(Path.GetDirectoryName(copy)!, $".{Path.GetFileName(copy)}.{Guid.NewGuid().ToString("N")[..8]}.cut-off{TagWriter.TempSuffix}"));
            logger.LogWarning("A move between drives was cut off; {Path} stays, its copy {Copy} is gone or set aside", keepTo ? move.To : move.From, copy);
            return (!keepTo, keepTo);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Coral could not set aside the copy {Path} of a move that was cut off", copy);
            return (true, true);
        }
    }

    private static bool SameBytes(string a, string b)
    {
        using var x = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.Read);
        return x.Length == y.Length && StreamCompare.SameRange(x, 0, x.Length, y, 0, y.Length);
    }

    /// <summary>Undo of a rename: every file back to its old name and folder, then the folders the rename made go.</summary>
    private async Task<List<FileResultDto>> UndoMoves(UndoRecord record, CancellationToken cancellationToken)
    {
        var results = new List<FileResultDto>();
        // A rename that still waits is dropped: the file keeps its name
        if (record.PendingRenames.Count > 0)
        {
            await context.PendingRenames.Where(r => record.PendingRenames.Contains(r.TrackId)).ExecuteDeleteAsync(cancellationToken);
            results.AddRange(record.PendingRenames.Select(id => new FileResultDto(id, "", FileOutcome.Saved, null, false)));
        }
        if (record.Moves.Count == 0)
            return results;
        var back = Scratch("rename");
        var roots = await context.MusicLibraries.Select(l => l.LibraryPath).ToListAsync(cancellationToken);
        bool Inside(string path) => roots.Any(root => RenamePlanner.IsInside(path, root));
        // The record is Coral's own, but its paths are checked as if they weren't: both ends in a music folder
        foreach (var move in Enumerable.Reverse(record.Moves).Where(m => m.Done && Inside(m.From) && Inside(m.To)))
        {
            var file = await context.AudioFiles.FirstOrDefaultAsync(f => f.FilePath == move.To, cancellationToken);
            var track = file == null ? null : await context.Tracks.FirstOrDefaultAsync(t => t.AudioFileId == file.Id, cancellationToken);
            var outcome = Move(move.To, move.From, back);
            if (outcome == TagWriteOutcome.Written && file != null)
                file.FilePath = move.From;
            if (track != null)
                results.Add(new FileResultDto(track.Id, Path.GetFileName(move.From), outcome == TagWriteOutcome.Written ? FileOutcome.Saved : FileOutcome.NotSaved,
                    outcome == TagWriteOutcome.Written ? null : "This file changed since.", false));
        }
        await context.SaveChangesAsync(cancellationToken);
        foreach (var folder in Enumerable.Reverse(record.CreatedFolders))
            RemoveIfEmpty(folder);
        foreach (var folder in record.Moves.Select(m => Path.GetDirectoryName(m.To)!).Distinct())
            RemoveIfEmpty(folder);
        return results;
    }
}
