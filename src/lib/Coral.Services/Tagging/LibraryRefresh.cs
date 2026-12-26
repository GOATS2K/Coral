using Microsoft.Extensions.Logging;
using Coral.Database;
using Coral.Services.ChannelWrappers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Tagging;

/// <summary>
/// Shows a change at once: the changed files are read again by a scan (it reads only files whose write time differs
/// from the one stored, so this clears the stored one), and the save waits for that scan for a short while.
/// </summary>
public interface ILibraryRefresh
{
    /// <param name="wait">False where the queue runs it: the next change must not wait for a scan.</param>
    Task Refresh(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken, bool wait = true);
}

public class LibraryRefresh(CoralDbContext context, IScanChannel scans, ILogger<LibraryRefresh> logger) : ILibraryRefresh
{
    /// <summary>How long a save waits for the scan; a long scan already running finishes the job later.</summary>
    public static TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(20);

    public async Task Refresh(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken, bool wait = true)
    {
        if (trackIds.Count == 0)
            return;
        var files = await context.Tracks.Where(t => trackIds.Contains(t.Id))
            .Select(t => new { t.AudioFileId, t.AudioFile.LibraryId }).ToListAsync(cancellationToken);
        var fileIds = files.Select(f => f.AudioFileId).ToList();
        await context.AudioFiles.Where(f => fileIds.Contains(f.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue), cancellationToken);

        var waits = new List<Task>();
        foreach (var libraryId in files.Select(f => f.LibraryId).Distinct())
        {
            var library = await context.MusicLibraries.FindAsync([libraryId], cancellationToken);
            if (library == null)
                continue;
            // With an id, every device hears of the scan and shows the change
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await scans.Queue(new ScanJob(library, RequestId: Guid.NewGuid(), Trigger: ScanTrigger.FileSystemEvent, Done: done), cancellationToken);
            waits.Add(done.Task);
        }
        if (!wait)
            return;
        try
        {
            await Task.WhenAll(waits).WaitAsync(Wait, cancellationToken);
        }
        catch (TimeoutException)
        {
            // The scan runs on; the library shows the change when it is done
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The save is done; a scan that fails (a file nobody may read) is the scan's to report, never the save's
            logger.LogWarning(e, "The scan after a tag editor change failed");
        }
    }
}
