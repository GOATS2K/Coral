using Coral.Database.Models;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Concurrent;
using Coral.Services.Indexer;

namespace Coral.Api;

public interface IScanReporter : IScanQueueListener
{
    void RegisterScan(Guid? requestId, int expectedTracks, MusicLibrary library);
    /// <summary>A scan starts, and still lists its files (on a large folder that takes a while).</summary>
    Task ScanStarted(Guid? requestId, MusicLibrary library, ScanTrigger trigger);
    /// <summary>Music files found so far while listing. ScanWorker calls it at most twice a second.</summary>
    Task FilesFound(Guid? requestId, int count);
    Task FilesCounted(Guid? requestId, int count);
    void AddExpectedEmbeddings(Guid? requestId, int count);
    /// <summary>One embedding job queued for a track the scan created.</summary>
    void EmbeddingQueued(Guid? requestId);
    /// <summary>Indexing is over: the scan completes now, or when its queued embeddings are done.</summary>
    Task IndexingFinished(Guid? requestId);
    Task ReportIndexOperation(Guid? requestId, IndexEvent indexEvent);
    Task ReportEmbeddingCompleted(Guid? requestId);
    Task CompleteScan(Guid? requestId);
    Task FailScan(Guid? requestId, string errorMessage);
    ScanJobProgress? GetProgress(Guid? requestId);
    List<ScanJobProgress> GetActiveScans();
}

/// <summary>
/// Tracks scans from the moment they are queued (<see cref="Queued"/>) until they end. The scan worker and the embedding
/// workers report at the same time, so each scan's state is an immutable <see cref="ScanJobProgress"/> swapped in one
/// step (<see cref="Update"/>). Each change gets back the state it made; side effects (hub events, completing) run after
/// the swap, from that state.
/// </summary>
public class ScanReporter : IScanReporter
{
    private readonly ConcurrentDictionary<Guid, ScanJobProgress> _scanJobs = new();
    private readonly IHubContext<LibraryHub, ILibraryHubClient> _hubContext;
    private readonly LibraryHubAdmins _admins;

    private readonly TrackListCache? _trackList;

    private readonly MergedNamesCache? _mergedNames;

    public ScanReporter(IHubContext<LibraryHub, ILibraryHubClient> hubContext, LibraryHubAdmins admins,
        TrackListCache? trackList = null, MergedNamesCache? mergedNames = null)
    {
        _hubContext = hubContext;
        _admins = admins;
        _trackList = trackList;
        _mergedNames = mergedNames;
    }

    public void RegisterScan(Guid? requestId, int expectedTracks, MusicLibrary library)
    {
        if (requestId == null) return;

        _ = _scanJobs.TryAdd(requestId.Value, NewProgress(requestId.Value, library) with
        {
            ExpectedTracks = expectedTracks,
            Started = true,
            Counted = true,
        });
    }

    private static ScanJobProgress NewProgress(Guid requestId, MusicLibrary library) => new()
    {
        RequestId = requestId,
        LibraryId = library.Id,
        LibraryName = library.LibraryPath,
        StartedAt = DateTime.UtcNow,
    };

    /// <summary>
    /// An index scan or a regroup is queued: clients show "Waiting to scan" from now on. Scheduled and file watcher scans stay quiet
    /// until their files are counted, as before.
    /// </summary>
    public async Task Queued(ScanJob job)
    {
        if (job.Type is ScanType.Rename or ScanType.Remove || job.RequestId is not { } requestId) return;

        var progress = NewProgress(requestId, job.Library) with
        {
            Counted = false,
            Trigger = job.Trigger,
            FromFileWatcher = job.Trigger == ScanTrigger.FileSystemEvent,
        };
        if (_scanJobs.TryAdd(requestId, progress) && !progress.Quiet) await EmitProgress(progress);
    }

    public async Task ScanStarted(Guid? requestId, MusicLibrary library, ScanTrigger trigger)
    {
        if (requestId == null) return;

        RegisterScan(requestId, 0, library);
        var progress = Update(requestId.Value, p => p with
        {
            StartedAt = DateTime.UtcNow,
            Started = true,
            Counted = false,
            Trigger = trigger,
            FromFileWatcher = trigger == ScanTrigger.FileSystemEvent,
        });
        // A scheduled scan mostly finds nothing new: clients hear of it once the files are counted
        if (progress != null && trigger != ScanTrigger.Scheduled) await EmitProgress(progress);
    }

    public async Task FilesFound(Guid? requestId, int count)
    {
        if (requestId == null) return;

        var progress = Update(requestId.Value, p => p.Counted ? p : p with { FilesFound = count });
        if (progress is { Counted: false, Quiet: false }) await EmitProgress(progress);
    }

    public async Task FilesCounted(Guid? requestId, int count)
    {
        if (requestId == null) return;

        var progress = Update(requestId.Value, p => p with { Started = true, Counted = true, ExpectedTracks = count, FilesFound = count });
        if (progress != null) await EmitProgress(progress);
    }

    /// <summary>
    /// Applies change to the scan's current state and swaps the result in, retrying when another change got there first.
    /// change must only build the new state: it can run more than once. Returns the state this call swapped in, or null
    /// when the scan is gone.
    /// </summary>
    private ScanJobProgress? Update(Guid requestId, Func<ScanJobProgress, ScanJobProgress> change)
    {
        while (_scanJobs.TryGetValue(requestId, out var current))
        {
            var next = change(current);
            if (_scanJobs.TryUpdate(requestId, next, current)) return next;
        }
        return null;
    }

    public void AddExpectedEmbeddings(Guid? requestId, int count)
    {
        if (requestId == null || count <= 0) return;

        // Not in ExpectedTracks: these tracks are in the library already, so "n of m tracks" would never reach m
        Update(requestId.Value, p => p with { EmbeddingsQueued = p.EmbeddingsQueued + count });
    }

    public void EmbeddingQueued(Guid? requestId)
    {
        if (requestId == null) return;

        Update(requestId.Value, p => p with { EmbeddingsQueued = p.EmbeddingsQueued + 1 });
    }

    public async Task IndexingFinished(Guid? requestId)
    {
        if (requestId == null) return;

        if (Update(requestId.Value, p => p with { IndexingDone = true }) is not { } progress) return;
        // The tracks are saved, and the apps load their lists again when they hear it.
        _trackList?.Clear();
        _mergedNames?.Clear();
        // Tracks are still to be analysed: clients can show the saved ones now, not when the scan completes.
        if (progress.EmbeddingsCompleted < progress.EmbeddingsQueued) await EmitProgress(progress);
        await CompleteWhenDone(requestId.Value);
    }

    /// <summary>Completes the scan once, when indexing is done and every queued embedding is.</summary>
    private async Task CompleteWhenDone(Guid requestId)
    {
        var turnedOn = false;
        Update(requestId, p =>
        {
            // decided again on each try: only the call whose swap turns Completing on completes the scan
            turnedOn = !p.Completing && p.IndexingDone && p.EmbeddingsCompleted >= p.EmbeddingsQueued;
            return turnedOn ? p with { Completing = true } : p;
        });
        if (turnedOn)
        {
            await CompleteScan(requestId);
        }
    }

    public async Task ReportIndexOperation(Guid? requestId, IndexEvent indexEvent)
    {
        if (requestId == null) return;

        var progress = Update(requestId.Value, p => indexEvent.Operation switch
        {
            IndexerOperation.Create => p with { TracksAdded = p.TracksAdded + 1 },
            IndexerOperation.Update => p with { TracksUpdated = p.TracksUpdated + 1 },
            IndexerOperation.Delete => p with { TracksDeleted = p.TracksDeleted + 1 },
            // counted by CountFiles, never indexed
            IndexerOperation.Skip => p with { TracksSkipped = p.TracksSkipped + 1, ExpectedTracks = p.ExpectedTracks - 1 },
            IndexerOperation.BatchSaved => p with { BatchesSaved = p.BatchesSaved + 1 },
            _ => p,
        });
        if (progress == null) return;

        await EmitProgress(progress);
    }

    public async Task ReportEmbeddingCompleted(Guid? requestId)
    {
        if (requestId == null) return;

        var progress = Update(requestId.Value, p => p with { EmbeddingsCompleted = p.EmbeddingsCompleted + 1 });
        if (progress == null) return;

        await EmitProgress(progress);
        await CompleteWhenDone(requestId.Value);
    }

    /// <summary>Ends the scan. Whoever removes it sends its one end event, complete or failed.</summary>
    public async Task CompleteScan(Guid? requestId)
    {
        if (requestId == null || !_scanJobs.TryRemove(requestId.Value, out var progress)) return;

        var completedAt = DateTime.UtcNow;
        await EmitScanComplete(new ScanCompleteDto
        {
            RequestId = requestId.Value,
            LibraryName = progress.LibraryName,
            TracksAdded = progress.TracksAdded,
            TracksUpdated = progress.TracksUpdated,
            TracksDeleted = progress.TracksDeleted,
            EmbeddingsCompleted = progress.EmbeddingsCompleted,
            Duration = completedAt - progress.StartedAt
        });
    }

    public async Task FailScan(Guid? requestId, string errorMessage)
    {
        if (requestId == null || !_scanJobs.TryRemove(requestId.Value, out var progress)) return;

        // What it saved before it failed is in the library
        _trackList?.Clear();
        var completedAt = DateTime.UtcNow;
        await EmitScanFailed(new ScanFailedDto
        {
            RequestId = requestId.Value,
            LibraryName = progress.LibraryName,
            ErrorMessage = errorMessage,
            Duration = completedAt - progress.StartedAt
        });
    }

    public ScanJobProgress? GetProgress(Guid? requestId)
    {
        if (requestId == null) return null;

        return _scanJobs.TryGetValue(requestId.Value, out var progress) ? progress : null;
    }

    public List<ScanJobProgress> GetActiveScans()
    {
        return _scanJobs.Values.ToList();
    }

    /// <summary>Sends one event to every client: admins get full, everyone else withoutPath.</summary>
    private Task Emit<T>(T full, T withoutPath, Func<ILibraryHubClient, T, Task> send)
    {
        var admins = _admins.ConnectionIds;
        return Task.WhenAll(
            send(_hubContext.Clients.Clients(admins), full),
            send(_hubContext.Clients.AllExcept(admins), withoutPath));
    }

    private Task EmitProgress(ScanJobProgress progress)
    {
        var scan = ScanProgressDto.From(progress);
        return Emit(scan, scan.WithoutPath(), (client, s) => client.LibraryScanProgress(s));
    }

    private async Task EmitScanComplete(ScanCompleteDto scanComplete)
    {
        // The apps load the library again: the Tracks list must too.
        _trackList?.Clear();
        _mergedNames?.Clear();
        await Emit(scanComplete, scanComplete.WithoutPath(), (client, s) => client.LibraryScanComplete(s));
    }

    private async Task EmitScanFailed(ScanFailedDto scanFailed)
    {
        await Emit(scanFailed, scanFailed.WithoutPath(), (client, s) => client.LibraryScanFailed(s));
    }
}
