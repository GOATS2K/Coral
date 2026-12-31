using Coral.Database;
using Coral.Database.Models;
using Coral.Services;
using Coral.Services.Mixes;
using Coral.Services.ChannelWrappers;
using Coral.Services.DataMigrations;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Workers;

public class ScanWorker : BackgroundService
{
    private readonly IScanChannel _scanChannel;
    private readonly DataMigrationStatus _migrations;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ScanWorker> _logger;
    private readonly Coral.Services.Tagging.TagStartup? _tagStartup;
    private readonly RunningScan _running;
    private readonly Coral.Services.Sharing.SharedAudioSignal? _sharedAudio;

    public ScanWorker(
        IScanChannel scanChannel,
        DataMigrationStatus migrations,
        IServiceScopeFactory scopeFactory,
        ILogger<ScanWorker> logger,
        Coral.Services.Tagging.TagStartup? tagStartup = null,
        RunningScan? running = null,
        Coral.Services.Sharing.SharedAudioSignal? sharedAudio = null)
    {
        _sharedAudio = sharedAudio;
        _running = running ?? new RunningScan();
        _scanChannel = scanChannel;
        _migrations = migrations;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _tagStartup = tagStartup;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("ScanWorker started!");

        // Data migrations change what scans read and write, never beside one: a cover a scan created between a
        // migration's read and its write failed it (2f5bb03 QA: UNIQUE constraint failed: Artworks.AlbumId). Scans
        // queued meanwhile wait in the channel.
        if (!_migrations.Completed.IsCompleted)
            _logger.LogInformation("Scans wait for the data migrations");
        await _migrations.Completed.WaitAsync(stoppingToken);
        // The tag editor's operations a crash cut off go on or back first, here, so no scan reads a file that is about to change back
        await RecoverTagging(stoppingToken);
        _tagStartup?.Done();
        await QueuePending(stoppingToken);

        await foreach (var job in _scanChannel.GetReader().ReadAllAsync(stoppingToken))
        {
            IScanReporter? reporter = null;
            try
            {
                if (job.Type != ScanType.Tagging)
                    _logger.LogInformation(
                        "Received scan job for library {Library} (Trigger: {Trigger}, RequestId: {RequestId})",
                        job.Library.LibraryPath,
                        job.Trigger,
                        job.RequestId?.ToString() ?? "none");

                await using var scope = _scopeFactory.CreateAsyncScope();
                reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();

                var removed = _running.Start(job.Type is ScanType.Remove or ScanType.Tagging ? Guid.Empty : job.Library.Id);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, removed);
                await ProcessScan(job, stop.Token);
                // New and replaced files of shared albums
                _sharedAudio?.Changed();
                job.Done?.TrySetResult();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Stopped the scan of {Library}. The next scan does the rest.", job.Library.LibraryPath);
                return;
            }
            catch (OperationCanceledException) when (reporter != null)
            {
                _logger.LogInformation("Stopped the scan of {Library}: the folder is being removed", job.Library.LibraryPath);
                job.Done?.TrySetCanceled();
                await reporter.FailScan(job.RequestId, FolderRemoved);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process scan job for library {Library}", job.Library.LibraryPath);
                job.Done?.TrySetException(ex);

                if (reporter != null && job.RequestId != null)
                {
                    await reporter.FailScan(job.RequestId, ex.Message);
                }
            }
        }

        _logger.LogWarning("ScanWorker stopped!");
    }

    /// <summary>The tag editor's unfinished operations, if there are any: never beside a scan, as this runs here.</summary>
    private async Task RecoverTagging(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            if (scope.ServiceProvider.GetService<Coral.Services.Tagging.TagUndoStore>() is not { } store || !store.HasUnfinished())
                return;
            await scope.ServiceProvider.GetRequiredService<Coral.Services.Tagging.TagEditService>().Recover(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "Coral could not finish the tag editor's unfinished changes; it tries again before the next scan");
        }
    }

    private const string FolderRemoved = "The folder was removed";

    /// <summary>Removals and regroups that were waiting or running when Coral stopped.</summary>
    private async Task QueuePending(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
            var pending = await context.MusicLibraries.AsNoTracking().Where(l => l.AlbumNamesPending || l.Removing).ToListAsync(cancellationToken);
            foreach (var library in pending)
                await _scanChannel.Queue(new ScanJob(library, library.Removing ? ScanType.Remove : ScanType.Regroup, RequestId: Guid.NewGuid()), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Never the end of the worker: the folder's next scan does the regroup
            _logger.LogError(e, "Failed to queue the pending removals and regroups");
        }
    }

    private async Task ProcessScan(ScanJob job, CancellationToken cancellationToken)
    {
        // Dispatch to appropriate handler based on scan type
        switch (job.Type)
        {
            case ScanType.Index:
                // An operation left unfinished (its drive was away) goes on or back before a scan can see its files
                await RecoverTagging(cancellationToken);
                await ProcessIndexScan(job, cancellationToken);
                break;
            case ScanType.Rename:
                await ProcessRenameScan(job, cancellationToken);
                break;
            case ScanType.Regroup:
                await RecoverTagging(cancellationToken);
                await ProcessRegroup(job, cancellationToken);
                break;
            case ScanType.Remove:
                await RecoverTagging(cancellationToken);
                await ProcessRemove(job);
                break;
            case ScanType.Tagging:
                await job.Work!(cancellationToken);
                break;
            default:
                _logger.LogError("Unknown scan type {ScanType} for library {Library}", job.Type, job.Library.LibraryPath);
                break;
        }
    }

    private async Task ProcessIndexScan(ScanJob job, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var scanner = scope.ServiceProvider.GetRequiredService<IDirectoryScanner>();
        var indexer = scope.ServiceProvider.GetRequiredService<IIndexerService>();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();
        var embeddingChannel = scope.ServiceProvider.GetRequiredService<IEmbeddingChannel>();
        await using var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();

        var library = await context.MusicLibraries.FindAsync([job.Library.Id], cancellationToken);
        if (library is not { Removing: false })
        {
            // Removed while its scan waited: no "Waiting to scan" stays behind
            _logger.LogWarning("Library {LibraryId} not found", job.Library.Id);
            await reporter.FailScan(job.RequestId, FolderRemoved);
            return;
        }

        // Waits for the GPU offer's answer or the restart after the GPU download; released then (GpuRuntimeService),
        // with a new scan. A scan the release queued itself runs, even if the flag isn't cleared yet.
        if (library.ScanHeld && !job.ReleasedFromHold)
        {
            _logger.LogInformation("The scan of {Library} waits for the GPU answer", library.LibraryPath);
            await reporter.CompleteScan(job.RequestId);
            return;
        }

        if (await indexer.TakeInFoldersInside(library, cancellationToken))
        {
            await reporter.CompleteScan(job.RequestId);
            return;
        }

        await reporter.ScanStarted(job.RequestId, library, job.Trigger);
        var files = await ListFiles(scanner, reporter, library, job, cancellationToken);
        _logger.LogInformation("Expecting {ExpectedTracks} tracks to process", files.Count);

        await reporter.FilesCounted(job.RequestId, files.Count);

        // Always run the indexing process even if there are no files
        // because DeleteMissingTracks needs to run to clean up orphaned tracks
        var directoryGroups = DirectoryScanner.Group(files).ToAsyncEnumerable();

        await IndexAndQueueAnalysis(indexer, directoryGroups, library, reporter, embeddingChannel, job.RequestId,
            _logger, cancellationToken);

        _logger.LogInformation("Completed indexing of {Directory}", library.LibraryPath);
        await FollowMixes(scope, cancellationToken);

        // Only check for missing embeddings on re-scans, not initial library additions
        // (initial scans already queue all tracks via Create events)
        if (job.Trigger != ScanTrigger.LibraryAdded)
        {
            var embeddingService = scope.ServiceProvider.GetRequiredService<IEmbeddingService>();
            var missingEmbeddingCount = await QueueMissingEmbeddings(
                context, embeddingService, embeddingChannel, library.Id, job.RequestId, cancellationToken);

            if (missingEmbeddingCount > 0)
            {
                reporter.AddExpectedEmbeddings(job.RequestId, missingEmbeddingCount);
                _logger.LogInformation("Queued {Count} existing tracks missing embeddings", missingEmbeddingCount);
            }
        }

        // Completes now if nothing was queued for embeddings, else when the last queued embedding is done. Files that
        // were updated or skipped queue none, so counting files (ExpectedTracks) would never complete such a scan.
        await reporter.IndexingFinished(job.RequestId);
    }

    /// <summary>The tracklists of mixes whose files moved find them again. A failure never stops the scan.</summary>
    private async Task FollowMixes(AsyncServiceScope scope, CancellationToken cancellationToken)
    {
        try
        {
            await scope.ServiceProvider.GetRequiredService<MixFiles>().FollowAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Couldn't check the files of the mixes. The next scan tries again.");
        }
    }

    /// <summary>How often clients hear how many files the listing found. Tests make it shorter.</summary>
    public static TimeSpan FoundInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Lists the files the scan reads, once (they are counted and indexed from this list). While the folder is listed,
    /// the files found so far go to the reporter at most every <see cref="FoundInterval"/>. Only this loop reports
    /// them, and it has ended before the caller reports the count, so no late number follows it.
    /// </summary>
    private static async Task<List<FileInfo>> ListFiles(IDirectoryScanner scanner, IScanReporter reporter,
        MusicLibrary library, ScanJob job, CancellationToken cancellationToken)
    {
        var found = new ListingCount();
        using var listed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var ticks = ReportFound(found, reporter, job.RequestId, listed.Token);
        try
        {
            return await scanner.ListFiles(library, job.Incremental, found, cancellationToken);
        }
        finally
        {
            await listed.CancelAsync();
            await ticks;
        }
    }

    private static async Task ReportFound(ListingCount found, IScanReporter reporter, Guid? requestId,
        CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(FoundInterval);
        var reported = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var now = found.Value;
                if (now == reported) continue;
                reported = now;
                await reporter.FilesFound(requestId, now);
            }
        }
        catch (OperationCanceledException)
        {
            // The listing ended
        }
    }

    /// <summary>
    /// Indexes the scanned folders and queues created and changed tracks for analysis. A track is queued only once the
    /// indexer has saved it: the analysis writes its key and mood into the track's row, so a row not yet saved would
    /// lose them. Created tracks are saved in batches (every 50 folders, then in FinalizeIndexing), so each batch is
    /// queued when it is saved, and a large first scan is analysed while it runs.
    /// </summary>
    public static async Task IndexAndQueueAnalysis(
        IIndexerService indexer,
        IAsyncEnumerable<DirectoryGroup> directoryGroups,
        MusicLibrary library,
        IScanReporter reporter,
        IEmbeddingChannel embeddingChannel,
        Guid? requestId,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var pending = new List<EmbeddingJob>();
        var changed = 0;

        async Task QueuePending()
        {
            foreach (var pendingJob in pending)
            {
                reporter.EmbeddingQueued(requestId);
                await embeddingChannel.GetWriter().WriteAsync(pendingJob, cancellationToken);
            }
            pending.Clear();
        }

        await foreach (var indexEvent in indexer.IndexDirectoryGroups(directoryGroups, library, cancellationToken))
        {
            await reporter.ReportIndexOperation(requestId, indexEvent);
            switch (indexEvent)
            {
                case { Operation: IndexerOperation.Create, Track: not null }:
                    pending.Add(new EmbeddingJob(indexEvent.Track, requestId));
                    break;
                case { Operation: IndexerOperation.Update, Track: not null }
                    when EmbeddingJob.NeedsReanalysis(indexEvent.Track):
                    pending.Add(new EmbeddingJob(indexEvent.Track, requestId, Reanalyse: true));
                    changed++;
                    break;
                case { Operation: IndexerOperation.BatchSaved }:
                    await QueuePending();
                    break;
            }
        }

        await indexer.FinalizeIndexing(library, cancellationToken);
        await QueuePending();

        if (changed > 0)
            logger.LogInformation("Queued {Count} changed tracks for key and mood analysis", changed);
    }

    /// <summary>
    /// Groups the folder's files without an album name again. Apps show it as a scan of these files. It isn't one: it
    /// leaves LastScan alone, so files changed meanwhile are still found, and no track is analysed again.
    /// </summary>
    private async Task ProcessRegroup(ScanJob job, CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var indexer = scope.ServiceProvider.GetRequiredService<IIndexerService>();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();

        var library = await context.MusicLibraries.AsNoTracking().SingleOrDefaultAsync(l => l.Id == job.Library.Id, cancellationToken);
        if (library is not { Removing: false })
        {
            _logger.LogWarning("Library {LibraryId} not found", job.Library.Id);
            await reporter.FailScan(job.RequestId, FolderRemoved);
            return;
        }

        await reporter.ScanStarted(job.RequestId, library, job.Trigger);
        var regroup = indexer.RegroupLooseFiles(library, count => reporter.FilesCounted(job.RequestId, count), cancellationToken);
        await foreach (var indexEvent in regroup)
            await reporter.ReportIndexOperation(job.RequestId, indexEvent);
        await reporter.IndexingFinished(job.RequestId);
    }

    /// <summary>Takes a folder out of Coral. Once it starts it finishes, also when Coral stops.</summary>
    private async Task ProcessRemove(ScanJob job)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();
        reporter.RegisterScan(job.RequestId, 0, job.Library);
        // Pressed twice, or queued again by a restart
        if (await context.MusicLibraries.AsNoTracking().AnyAsync(l => l.Id == job.Library.Id && l.Removing))
        {
            try
            {
                scope.ServiceProvider.GetService<Coral.Services.Tagging.TagEditService>()?.SetAside(job.Library.LibraryPath);
                await scope.ServiceProvider.GetRequiredService<IIndexerService>().RemoveLibrary(job.Library);
            }
            catch
            {
                // Nothing was removed: an ordinary folder again
                context.ChangeTracker.Clear();
                await context.MusicLibraries.Where(l => l.Id == job.Library.Id).ExecuteUpdateAsync(set => set.SetProperty(l => l.Removing, false));
                throw;
            }
        }
        // The apps load the library again when they hear it
        await reporter.CompleteScan(job.RequestId);
    }

    private async Task ProcessRenameScan(ScanJob job, CancellationToken cancellationToken)
    {
        if (job.Renames == null || !job.Renames.Any())
        {
            _logger.LogWarning("ProcessRenameScan called without any renames for library {Library}", job.Library.LibraryPath);
            return;
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var indexer = scope.ServiceProvider.GetRequiredService<IIndexerService>();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();

        _logger.LogInformation("Processing {Count} rename operations for library {Library}",
            job.Renames.Count, job.Library.LibraryPath);

        // Register scan with reporter (no expected tracks for renames)
        reporter.RegisterScan(job.RequestId, 0, job.Library);

        // Process each rename operation
        foreach (var rename in job.Renames)
        {
            try
            {
                await indexer.HandleRename(rename.OldPath, rename.NewPath);
                _logger.LogInformation("Successfully renamed {OldPath} to {NewPath}", rename.OldPath, rename.NewPath);

                // Report rename operation
                await reporter.ReportIndexOperation(job.RequestId, new IndexEvent(
                    IndexerOperation.Update,
                    rename.NewPath,
                    null  // Track will be populated by indexer if needed
                ));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to rename {OldPath} to {NewPath}", rename.OldPath, rename.NewPath);
                // Continue with other renames even if one fails
            }
        }

        await FollowMixes(scope, cancellationToken);

        // Complete the scan immediately (no embeddings needed for renames)
        await reporter.CompleteScan(job.RequestId);
        _logger.LogInformation("Completed processing {Count} renames for library {Library}",
            job.Renames.Count, job.Library.LibraryPath);
    }

    /// <summary>
    /// Finds tracks in the library that are eligible for embeddings but don't have one yet,
    /// and queues them for embedding generation.
    /// </summary>
    private async Task<int> QueueMissingEmbeddings(
        CoralDbContext context,
        IEmbeddingService embeddingService,
        IEmbeddingChannel embeddingChannel,
        Guid libraryId,
        Guid? requestId,
        CancellationToken cancellationToken)
    {
        const int minDurationSeconds = 60;
        const int maxDurationSeconds = 60 * 15; // 15 minutes

        // Get all track IDs in the library that are eligible for embeddings
        var eligibleTrackIds = await context.Tracks
            .Where(t => t.AudioFile.LibraryId == libraryId)
            .Where(t => t.DurationInSeconds >= minDurationSeconds && t.DurationInSeconds <= maxDurationSeconds)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        if (eligibleTrackIds.Count == 0)
            return 0;

        // Get all track IDs that already have embeddings or have previously failed
        var trackIdsWithEmbeddings = await embeddingService.GetAllTrackIdsWithEmbeddingsAsync();
        var failedTrackIds = await embeddingService.GetAllFailedTrackIdsAsync();

        // Find tracks missing embeddings (exclude those that have failed)
        var missingEmbeddingIds = eligibleTrackIds
            .Where(id => !trackIdsWithEmbeddings.Contains(id) && !failedTrackIds.Contains(id))
            .ToList();

        if (missingEmbeddingIds.Count == 0)
            return 0;

        // EF.Parameter sends the list as one parameter: SQLite takes 32,766, and a big library has more tracks waiting
        var tracksToQueue = await context.Tracks
            .AsNoTracking()
            .Include(t => t.AudioFile)
            .Where(t => EF.Parameter(missingEmbeddingIds).Contains(t.Id))
            .ToListAsync(cancellationToken);

        // Queue them for embedding generation
        foreach (var track in tracksToQueue)
        {
            await embeddingChannel.GetWriter().WriteAsync(
                new EmbeddingJob(track, requestId),
                cancellationToken);
        }

        return tracksToQueue.Count;
    }
}
