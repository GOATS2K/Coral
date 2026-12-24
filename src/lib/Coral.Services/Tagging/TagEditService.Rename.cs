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
        try
        {
            var result = await queue.Run(ct => Guarded(userId, async () =>
            {
                await RememberTemplate(userId, request.Template, rename: true, ct);
                return await RenameFiles(userId, request, ct);
            }, ct));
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

        // Every move written down before the first: a rename cut off is finished or taken back at the next start
        var record = undo.Begin(userId, "rename");
        var moving = plan.Results.Where(r => r.Changes).ToList();
        foreach (var r in moving)
        {
            var proof = File.Exists(r.From) ? FileProof.Of(r.From) : null;
            record.Steps.Add(new TagStep { Kind = TagStepKind.Move, Path = r.From, Target = r.Target, TrackId = r.TrackId, Old = proof, New = proof });
        }
        steps.Journal(userId, record);
        var results = new List<FileResultDto>();
        var covers = CoverMoves(plan);
        foreach (var step in record.Steps.ToList())
        {
            _progress.Set(userId, SaveKind.Rename, results.Count, moving.Count);
            var track = tracks.First(t => t.Track.Id == step.TrackId);
            var name = Path.GetFileName(track.Path);
            if (!RenamePlanner.IsInside(step.Target, track.LibraryRoot))
            {
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, CheckReason, false));
                continue;
            }
            var moved = OperatingSystem.IsWindows() && playing.IsPlaying(track.Track.Id)
                ? new TagWriteResult(TagWriteOutcome.InUse)
                : await RunMove(userId, record, step, cancellationToken);
            if (moved.Outcome == TagWriteOutcome.InUse)
            {
                // Windows can't rename a file that is open: it waits, and its move stays planned in this save
                await WaitRename(userId, track.Track.Id, step.Target, record, cancellationToken);
                steps.Journal(userId, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
                continue;
            }
            results.Add(moved.Ok
                ? new FileResultDto(track.Track.Id, name, FileOutcome.Saved, null, false)
                : new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved,
                    moved.Outcome is TagWriteOutcome.ChangedSince or TagWriteOutcome.NameTaken ? SameNameReason : Reason(moved), false));
        }

        // The cover image follows when the whole album's folder moved; then the old folder goes if nothing is left
        foreach (var (image, target) in covers)
        {
            var folder = Path.GetDirectoryName(image)!;
            if (Directory.EnumerateFiles(folder).Any(DirectoryScanner.IsAudioPath))
                continue;
            var step = new TagStep { Kind = TagStepKind.Move, Path = image, Target = target, Old = FileProof.Of(image) };
            step.New = step.Old;
            record.Steps.Add(step);
            steps.Journal(userId, record);
            await RunMove(userId, record, step, cancellationToken);
        }
        foreach (var folder in record.Steps.Where(s => s.State == TagStepState.Done).Select(s => Path.GetDirectoryName(s.Path)!).Distinct())
            RemoveIfEmpty(folder, userId, record);

        Finish(userId, record);
        var saved = results.Count(r => r.Outcome != FileOutcome.NotSaved);
        return new TagsSaveResultDto(results, saved, saved > 0);
    }

    /// <summary>Removes a folder the operation emptied, written down first in the operation (when there is one).</summary>
    private void RemoveIfEmpty(string folder, Guid userId = default, TagOperation? operation = null)
    {
        try
        {
            if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any())
                return;
            if (operation != null)
            {
                operation.RemovedFolders.Add(folder);
                steps.Journal(userId, operation);
            }
            own.Add(folder);
            Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(e, "Kept the folder {Folder}", folder);
        }
    }

    private async Task WaitRename(Guid userId, Guid trackId, string target, TagOperation record, CancellationToken cancellationToken)
    {
        // Written down before the waiting row is saved: a rename taken back never runs later
        record.PendingRenames.Add(trackId);
        steps.Journal(userId, record);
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
            var from = file.FilePath;
            var proof = File.Exists(from) ? FileProof.Of(from) : null;
            var moved = await RunWaiting(row.TrackId, async operation =>
            {
                var step = new TagStep { Kind = TagStepKind.Move, Path = from, Target = row.TargetPath, TrackId = row.TrackId, Old = proof, New = proof };
                operation.Steps.Add(step);
                steps.Journal(Guid.Empty, operation);
                return (await RunMove(Guid.Empty, operation, step, cancellationToken), step);
            });
            if (moved.Outcome == TagWriteOutcome.InUse)
                continue;
            if (moved.Ok)
            {
                RemoveIfEmpty(Path.GetDirectoryName(from)!);
                done.Add(row.TrackId);
            }
            else
                logger.LogWarning("Coral could not rename {Path} as it waited to ({Outcome})", from, moved.Outcome);
            context.PendingRenames.Remove(row);
        }
        return done;
    }
}
