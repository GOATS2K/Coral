using Coral.Database.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Indexer;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// The scan worker and the embedding workers report to one ScanReporter at the same time.
/// These tests start the racing calls together on one gate and count the events the clients get.
/// </summary>
public class ScanReporterTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Counts what clients receive. Thread-safe, since the calls race.</summary>
    private class CountingClient : ILibraryHubClient
    {
        private int _progress;
        private int _complete;
        private int _failed;
        public readonly System.Collections.Concurrent.ConcurrentQueue<ScanCompleteDto> Completed = new();

        public int ProgressCount => Volatile.Read(ref _progress);
        public int CompleteCount => Volatile.Read(ref _complete);
        public int FailedCount => Volatile.Read(ref _failed);

        public readonly System.Collections.Concurrent.ConcurrentQueue<ScanProgressDto> Progress = new();

        public Task LibraryScanProgress(ScanProgressDto progress)
        {
            Progress.Enqueue(progress);
            Interlocked.Increment(ref _progress);
            return Task.CompletedTask;
        }

        public Task LibraryScanComplete(ScanCompleteDto scanComplete)
        {
            Completed.Enqueue(scanComplete);
            Interlocked.Increment(ref _complete);
            return Task.CompletedTask;
        }

        public Task MixChanged(Guid trackId) => Task.CompletedTask;
        public Task MixMoved(Guid trackId, Coral.Dto.Models.MixProgressDto progress) => Task.CompletedTask;

        public Task LibraryScanFailed(ScanFailedDto scanFailed)
        {
            Interlocked.Increment(ref _failed);
            return Task.CompletedTask;
        }
    }

    private static (ScanReporter Reporter, CountingClient Client) Create()
    {
        var client = new CountingClient();
        var hub = Substitute.For<IHubContext<LibraryHub, ILibraryHubClient>>();
        hub.Clients.AllExcept(Arg.Any<IReadOnlyList<string>>()).Returns(client);
        return (new ScanReporter(hub, new LibraryHubAdmins()), client);
    }

    [Fact]
    public async Task IndexingFinished_EmbeddingsQueued_EmptiesTheTrackList()
    {
        // QA (task 466): the analysis can take hours, and the apps load their lists again when the tracks are saved.
        var client = new CountingClient();
        var hub = Substitute.For<IHubContext<LibraryHub, ILibraryHubClient>>();
        hub.Clients.AllExcept(Arg.Any<IReadOnlyList<string>>()).Returns(client);
        var trackList = new Coral.Services.TrackListCache();
        var reporter = new ScanReporter(hub, new LibraryHubAdmins(), trackList);
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 1, Library);
        reporter.EmbeddingQueued(id);
        trackList.Keep([new(Guid.NewGuid(), "Old", "Album", "Artist", ["Artist"])], trackList.Version);

        await reporter.IndexingFinished(id);

        Assert.Null(trackList.Keys);
        Assert.Equal(0, client.CompleteCount);
    }

    private static readonly MusicLibrary Library = new() { Id = Guid.NewGuid(), LibraryPath = "/music" };

    /// <summary>Runs each action on the thread pool, all released by one gate.</summary>
    private static async Task Together(params Func<Task>[] actions)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = actions.Select(action => Task.Run(async () =>
        {
            await gate.Task;
            await action();
        })).ToArray();
        gate.SetResult();
        await Task.WhenAll(tasks).WaitAsync(Timeout);
    }

    [Fact]
    public async Task LastEmbeddingAndIndexingFinishTogether_CompletesOnce()
    {
        for (var round = 0; round < 200; round++)
        {
            var (reporter, client) = Create();
            var id = Guid.NewGuid();
            reporter.RegisterScan(id, 1, Library);
            reporter.EmbeddingQueued(id);

            await Together(
                () => reporter.IndexingFinished(id),
                () => reporter.ReportEmbeddingCompleted(id));

            Assert.Equal(1, client.CompleteCount);
            Assert.Null(reporter.GetProgress(id));
        }
    }

    [Fact]
    public async Task ManyEmbeddingsAtOnce_CountIsExactAndCompletesOnce()
    {
        const int embeddings = 64;
        var (reporter, client) = Create();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, embeddings, Library);
        for (var i = 0; i < embeddings; i++) reporter.EmbeddingQueued(id);
        await reporter.IndexingFinished(id);
        Assert.Equal(0, client.CompleteCount);

        await Together(Enumerable.Range(0, embeddings)
            .Select(_ => (Func<Task>)(() => reporter.ReportEmbeddingCompleted(id))).ToArray());

        Assert.Equal(1, client.CompleteCount);
        Assert.True(client.Completed.TryPeek(out var complete));
        Assert.Equal(embeddings, complete.EmbeddingsCompleted);
        // One per embedding, and the one that says the tracks are in.
        Assert.Equal(embeddings + 1, client.ProgressCount);
    }

    [Fact]
    public async Task IndexingFinished_NoEmbeddingsQueued_CompletesAtOnce()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 3, Library);

        await reporter.IndexingFinished(id);

        Assert.Equal(1, client.CompleteCount);
        Assert.Null(reporter.GetProgress(id));
        Assert.Empty(reporter.GetActiveScans());
    }

    [Fact]
    public async Task IndexingFinished_EmbeddingsQueued_SaysTheTracksAreIn()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 1, Library);
        reporter.EmbeddingQueued(id);
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Update, "a.flac", null));
        Assert.False(Assert.Single(client.Progress).IndexingDone);

        await reporter.IndexingFinished(id);

        Assert.True(client.Progress.Last().IndexingDone);
        Assert.Equal(0, client.CompleteCount);
    }

    [Fact]
    public async Task IndexingFinished_EmbeddingsQueued_WaitsForTheLastOne()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 1, Library);
        reporter.EmbeddingQueued(id);
        reporter.AddExpectedEmbeddings(id, 2);

        await reporter.IndexingFinished(id);
        await reporter.ReportEmbeddingCompleted(id);
        await reporter.ReportEmbeddingCompleted(id);

        Assert.Equal(0, client.CompleteCount);
        var progress = reporter.GetProgress(id);
        Assert.NotNull(progress);
        // Tracks that only miss their analysis aren't tracks to read.
        Assert.Equal(1, progress.ExpectedTracks);
        Assert.Equal(2, progress.EmbeddingsCompleted);

        await reporter.ReportEmbeddingCompleted(id);

        Assert.Equal(1, client.CompleteCount);
        Assert.Null(reporter.GetProgress(id));
    }

    [Fact]
    public async Task AScanSaysWhenItCountsWhenItSavesAndWhoStartedIt()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();

        await reporter.ScanStarted(id, Library, ScanTrigger.LibraryAdded);
        await reporter.FilesCounted(id, 80);
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.BatchSaved, "", null));
        await reporter.ScanStarted(Guid.NewGuid(), Library, ScanTrigger.FileSystemEvent);

        var events = client.Progress.ToList();
        Assert.Equal([false, true, true, false], events.Select(e => e.Counted));
        Assert.Equal([0, 80, 80, 0], events.Select(e => e.ExpectedTracks));
        Assert.Equal([0, 0, 1, 0], events.Select(e => e.BatchesSaved));
        Assert.Equal([false, false, false, true], events.Select(e => e.FromFileWatcher));
    }

    [Fact]
    public async Task AScheduledScanIsQuietUntilItsFilesAreCounted()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();

        await reporter.ScanStarted(id, Library, ScanTrigger.Scheduled);
        Assert.Empty(client.Progress);
        await reporter.FilesCounted(id, 2);

        Assert.Equal(2, Assert.Single(client.Progress).ExpectedTracks);
    }

    [Fact]
    public async Task ReportIndexOperation_CountsEachOperation()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 5, Library);

        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Create, "a", null));
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Create, "b", null));
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Update, "c", null));
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Delete, "d", null));
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Skip, "e", null));
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.BatchSaved, string.Empty, null));

        var progress = reporter.GetProgress(id);
        Assert.NotNull(progress);
        Assert.Equal(2, progress.TracksAdded);
        Assert.Equal(1, progress.TracksUpdated);
        Assert.Equal(1, progress.TracksDeleted);
        Assert.Equal(1, progress.TracksSkipped);
        Assert.Equal(4, progress.ExpectedTracks);
        Assert.Equal(6, client.ProgressCount);
        Assert.Equal(1, progress.BatchesSaved);

        await reporter.IndexingFinished(id);
        Assert.True(client.Completed.TryPeek(out var complete));
        Assert.Equal(2, complete.TracksAdded);
        Assert.Equal(1, complete.TracksUpdated);
        Assert.Equal(1, complete.TracksDeleted);
    }

    [Fact]
    public async Task FailScan_SendsTheFailureAndForgetsTheScan()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 1, Library);

        await reporter.FailScan(id, "disk gone");

        Assert.Equal(1, client.FailedCount);
        Assert.Equal(0, client.CompleteCount);
        Assert.Null(reporter.GetProgress(id));
    }

    [Fact]
    public async Task FailAndCompleteRace_SendOneEndEvent()
    {
        for (var round = 0; round < 200; round++)
        {
            var (reporter, client) = Create();
            var id = Guid.NewGuid();
            reporter.RegisterScan(id, 1, Library);

            await Together(
                () => reporter.IndexingFinished(id),
                () => reporter.FailScan(id, "disk gone"));

            Assert.Equal(1, client.CompleteCount + client.FailedCount);
            Assert.Null(reporter.GetProgress(id));
        }
    }

    [Fact]
    public async Task UnknownScan_IsIgnored()
    {
        var (reporter, client) = Create();
        var id = Guid.NewGuid();

        reporter.EmbeddingQueued(id);
        reporter.AddExpectedEmbeddings(id, 2);
        await reporter.ReportIndexOperation(id, new IndexEvent(IndexerOperation.Create, "a", null));
        await reporter.ReportEmbeddingCompleted(id);
        await reporter.IndexingFinished(id);
        await reporter.CompleteScan(id);
        await reporter.FailScan(id, "x");
        await reporter.IndexingFinished(null);

        Assert.Equal(0, client.ProgressCount + client.CompleteCount + client.FailedCount);
    }
}
