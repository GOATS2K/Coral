using System.Collections.Concurrent;
using Coral.Api.Controllers;
using Coral.Api.Workers;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services;
using Coral.Services.Tagging;
using Coral.Services.ChannelWrappers;
using Coral.Services.DataMigrations;
using Coral.Services.Indexer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// A scan shows from the moment it is queued: waiting, listing with a growing count, reading, done. The real
/// ScanChannel, ScanReporter, ScanWorker and api/music-folders; the folder listing is a fake the test holds.
/// </summary>
public sealed class ScanQueueTests : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private sealed class Client : ILibraryHubClient
    {
        public readonly ConcurrentQueue<ScanProgressDto> Progress = new();
        public readonly ConcurrentQueue<ScanCompleteDto> Completed = new();
        public readonly ConcurrentQueue<ScanFailedDto> Failed = new();

        public Task LibraryScanProgress(ScanProgressDto progress)
        {
            Progress.Enqueue(progress);
            return Task.CompletedTask;
        }

        public Task LibraryScanComplete(ScanCompleteDto scanComplete)
        {
            Completed.Enqueue(scanComplete);
            return Task.CompletedTask;
        }

        public Task MixChanged(Guid trackId) => Task.CompletedTask;
        public Task MixMoved(Guid trackId, Coral.Dto.Models.MixProgressDto progress) => Task.CompletedTask;

        public Task LibraryScanFailed(ScanFailedDto scanFailed)
        {
            Failed.Enqueue(scanFailed);
            return Task.CompletedTask;
        }
    }

    /// <summary>Lists a folder the test controls: it finds files one by one, and ends (or throws) when told.</summary>
    private sealed class HeldListing : IDirectoryScanner
    {
        public sealed class Folder
        {
            public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly TaskCompletionSource<Exception?> End = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public ListingCount? Count;
            public int Found;
            public void Find(int n)
            {
                for (var i = 0; i < n; i++) Count!.Add();
                Found += n;
            }
        }

        public readonly ConcurrentDictionary<string, Folder> Folders = new();

        public Folder For(string path) => Folders.GetOrAdd(path, _ => new Folder());

        public Task<int> CountFiles(MusicLibrary library, bool incremental = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<DirectoryGroup> ScanLibrary(MusicLibrary library, bool incremental = false,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async Task<List<FileInfo>> ListFiles(MusicLibrary library, bool incremental, ListingCount? found = null,
            CancellationToken cancellationToken = default)
        {
            var folder = For(library.LibraryPath);
            folder.Count = found;
            folder.Started.TrySetResult();
            if (await folder.End.Task.WaitAsync(cancellationToken) is { } error) throw error;
            return Enumerable.Range(0, folder.Found)
                .Select(i => new FileInfo(Path.Join(library.LibraryPath, "album", $"{i}.flac"))).ToList();
        }
    }

    /// <summary>Each context opens its own connection, as in Coral: the worker and the test can't use one at the same time.</summary>
    private readonly string _database = $"Data Source=scan-queue-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection _connection; // the database lives as long as this
    private readonly ServiceProvider _services;
    private readonly Client _client = new();
    private readonly HeldListing _listing = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _worker;
    private readonly RunningScan _running = new();
    private readonly string _undoFolder = Path.Combine(Path.GetTempPath(), $"coral-scan-queue-{Guid.NewGuid():N}");
    private readonly TagUndoStore _undo;

    public ScanQueueTests()
    {
        _undo = new TagUndoStore(_undoFolder);
        _connection = new SqliteConnection(_database);
        _connection.Open();
        var hub = Substitute.For<IHubContext<LibraryHub, ILibraryHubClient>>();
        hub.Clients.AllExcept(Arg.Any<IReadOnlyList<string>>()).Returns(_client);
        var indexer = Substitute.For<IIndexerService>();
        indexer.IndexDirectoryGroups(Arg.Any<IAsyncEnumerable<DirectoryGroup>>(), Arg.Any<MusicLibrary>(), Arg.Any<CancellationToken>())
            .Returns(AsyncEnumerable.Empty<IndexEvent>());
        var migrations = new DataMigrationStatus();
        migrations.Complete();

        _services = new ServiceCollection()
            .AddLogging()
            .AddDbContext<CoralDbContext>(o => o.UseSqlite(_database))
            .AddSingleton(hub)
            .AddSingleton<LibraryHubAdmins>()
            .AddSingleton<ScanReporter>()
            .AddSingleton<IScanReporter>(sp => sp.GetRequiredService<ScanReporter>())
            .AddSingleton<IScanQueueListener>(sp => sp.GetRequiredService<ScanReporter>())
            .AddSingleton<IScanChannel, ScanChannel>()
            .AddSingleton<IDirectoryScanner>(_listing)
            .AddSingleton(indexer)
            .AddSingleton<IEmbeddingChannel, EmbeddingChannel>()
            .AddSingleton(Substitute.For<IEmbeddingService>())
            .AddSingleton(migrations)
            .AddSingleton(_undo)
            .AddSingleton(new OwnChanges(TimeProvider.System))
            .AddSingleton<TagSteps>()
            .AddSingleton<TagWriter>()
            .AddSingleton<TagWriteQueue>()
            .AddSingleton<Coral.Services.RemoteControl.PlayingTracks>()
            .AddSingleton(Substitute.For<ILibraryRefresh>())
            .AddSingleton(Substitute.For<IArtworkService>())
            .AddScoped<TagEditService>()
            .BuildServiceProvider();
        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CoralDbContext>().Database.EnsureCreated();
        ScanWorker.FoundInterval = TimeSpan.FromMilliseconds(20);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_worker != null) await _worker.WaitAsync(Timeout);
        await _services.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_undoFolder)) Directory.Delete(_undoFolder, recursive: true);
    }

    private IScanReporter Reporter => _services.GetRequiredService<IScanReporter>();
    private IScanChannel Channel => _services.GetRequiredService<IScanChannel>();

    private void StartWorker()
    {
        var worker = new ScanWorker(Channel, _services.GetRequiredService<DataMigrationStatus>(),
            _services.GetRequiredService<IServiceScopeFactory>(), NullLogger<ScanWorker>.Instance, running: _running);
        _worker = worker.StartAsync(_stop.Token).ContinueWith(_ => worker.ExecuteTask ?? Task.CompletedTask).Unwrap();
    }

    private async Task<MusicLibrary> AddLibrary(string path, bool held = false)
    {
        using var scope = _services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var library = new MusicLibrary { LibraryPath = path, AudioFiles = [], ScanHeld = held };
        context.MusicLibraries.Add(library);
        await context.SaveChangesAsync();
        return library;
    }

    private async Task<Guid> Queue(MusicLibrary library, ScanTrigger trigger = ScanTrigger.LibraryAdded,
        bool releasedFromHold = false)
    {
        var id = Guid.NewGuid();
        await Channel.Queue(new ScanJob(library, RequestId: id, Trigger: trigger, ReleasedFromHold: releasedFromHold));
        return id;
    }

    /// <summary>GET api/music-folders, as the apps read it.</summary>
    private async Task<MusicFolderDto> Folder(MusicLibrary library)
    {
        using var scope = _services.CreateScope();
        var controller = new MusicFoldersController(scope.ServiceProvider.GetRequiredService<CoralDbContext>(),
            Substitute.For<ILibraryService>(), Reporter, null!, new FolderCounter(), Substitute.For<IIndexerService>());
        var result = (OkObjectResult)(await controller.GetMusicFolders()).Result!;
        return ((List<MusicFolderDto>)result.Value!).Single(f => f.Id == library.Id);
    }

    private static async Task Until(Func<Task<bool>> condition, string what)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (!await condition())
        {
            if (timeout.IsCancellationRequested) Assert.Fail($"Timed out waiting for {what}");
            await Task.Delay(10);
        }
    }

    private Task Until(Func<bool> condition, string what) => Until(() => Task.FromResult(condition()), what);

    /// <summary>The clients heard that the scan ended. The reporter forgets a scan before it sends this.</summary>
    private Task Ended(Guid id) => Until(
        () => _client.Completed.Any(s => s.RequestId == id) || _client.Failed.Any(s => s.RequestId == id), "the scan to end");

    [Fact]
    public async Task TwoFoldersAddedAtOnce_EachWaitsThenListsThenReadsThenEnds()
    {
        var first = await AddLibrary("/music/first");
        var second = await AddLibrary("/music/second");
        var firstId = await Queue(first);
        var secondId = await Queue(second);

        // Queued, before the worker runs: both wait, the clients heard of both, and the old field stays empty
        foreach (var (library, id) in new[] { (first, firstId), (second, secondId) })
        {
            var folder = await Folder(library);
            Assert.Null(folder.Scan);
            Assert.Equal(ScanPhase.Waiting, folder.PendingScan?.Phase);
            Assert.Contains(_client.Progress, p => p.RequestId == id && p.Phase == ScanPhase.Waiting);
        }

        StartWorker();
        var listing = _listing.For(first.LibraryPath);
        await listing.Started.Task.WaitAsync(Timeout);
        Assert.Equal(ScanPhase.Listing, (await Folder(first)).PendingScan?.Phase);
        Assert.Equal(ScanPhase.Waiting, (await Folder(second)).PendingScan?.Phase);

        // The count grows while the folder is listed
        listing.Find(40);
        await Until(async () => (await Folder(first)).PendingScan?.FilesFound == 40, "40 files found");
        await Until(() => _client.Progress.Any(p => p.RequestId == firstId && p is { Phase: ScanPhase.Listing, FilesFound: 40 }),
            "the clients to hear of 40 files");
        listing.Find(80);
        await Until(async () => (await Folder(first)).PendingScan?.FilesFound == 120, "120 files found");
        Assert.Null((await Folder(first)).Scan);

        // Listed: the count is the files found, and the second folder starts
        listing.End.SetResult(null);
        await Ended(firstId);
        var counted = _client.Progress.Last(p => p.RequestId == firstId && p.Counted);
        Assert.Equal(120, counted.ExpectedTracks);
        Assert.Equal(ScanPhase.Reading, counted.Phase);
        // No tick after the count
        var events = _client.Progress.Where(p => p.RequestId == firstId).ToList();
        Assert.All(events.SkipWhile(p => !p.Counted), p => Assert.True(p.Counted));

        var next = _listing.For(second.LibraryPath);
        await next.Started.Task.WaitAsync(Timeout);
        Assert.Equal(ScanPhase.Listing, (await Folder(second)).PendingScan?.Phase);
        next.End.SetResult(null);
        await Ended(secondId);

        Assert.Empty(Reporter.GetActiveScans());
        Assert.Null((await Folder(first)).PendingScan);
        Assert.Equal(2, _client.Completed.Count);
    }

    /// <summary>
    /// The tag editor's work runs in the scan worker's queue: queued behind a scan, it waits until the scan has ended,
    /// so no scan ever runs beside a rename or its Undo; and it never shows as a scan.
    /// </summary>
    [Fact]
    public async Task TagEditorWork_WaitsForTheScanBeforeIt_AndShowsNoScan()
    {
        var library = await AddLibrary("/music/tagging");
        var id = await Queue(library);
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Channel.Queue(new ScanJob(new MusicLibrary { LibraryPath = "" }, ScanType.Tagging, Work: _ =>
        {
            ran.SetResult();
            return Task.CompletedTask;
        }));

        StartWorker();
        var listing = _listing.For(library.LibraryPath);
        await listing.Started.Task.WaitAsync(Timeout);
        Assert.False(ran.Task.IsCompleted);

        listing.End.SetResult(null);
        await Ended(id);
        await ran.Task.WaitAsync(Timeout);
        Assert.Empty(Reporter.GetActiveScans());
        Assert.Single(_client.Completed);
    }

    [Fact]
    public async Task WhileReading_TheScanIsInScanAsBefore()
    {
        var library = await AddLibrary("/music/reading");
        var id = await Queue(library, ScanTrigger.Manual);
        await Reporter.ScanStarted(id, library, ScanTrigger.Manual);
        await Reporter.FilesCounted(id, 8300);

        var folder = await Folder(library);
        Assert.Equal(8300, folder.Scan?.ExpectedTracks);
        Assert.Equal(ScanPhase.Reading, folder.Scan?.Phase);
        Assert.Null(folder.PendingScan);
    }

    /// <summary>A big library whose server restarted before its tracks were analysed: more ids than SQLite takes as parameters.</summary>
    [Fact]
    public async Task AScanOfABigLibrary_QueuesEveryTrackThatWaitsForAnalysis()
    {
        const int tracks = 33_000;
        var library = await AddLibrary("/music/big");
        var embeddings = _services.GetRequiredService<IEmbeddingService>();
        embeddings.GetAllTrackIdsWithEmbeddingsAsync().Returns([]);
        embeddings.GetAllFailedTrackIdsAsync().Returns([]);
        static string Id(string kind, string n) => $"'{kind}-0000-4000-8000-' || printf('%012X', {n})";
        using (var scope = _services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().Database.ExecuteSqlRawAsync($"""
                CREATE TABLE N AS WITH RECURSIVE x(n) AS (SELECT 0 UNION ALL SELECT n + 1 FROM x WHERE n < {tracks - 1}) SELECT n FROM x;
                INSERT INTO AudioMetadata (Id, Bitrate, Codec, SampleRate) VALUES ({Id("99999999", "0")}, 900, 'FLAC', 44100);
                INSERT INTO Albums (Id, Name, IsCompilation, SearchText) VALUES ({Id("EEEEEEEE", "0")}, 'Album', 0, '');
                INSERT INTO AudioFiles (Id, FilePath, FileSizeInBytes, AudioMetadataId, LibraryId)
                    SELECT {Id("AAAAAAAA", "n")}, '/music/big/' || n || '.flac', '1000', {Id("99999999", "0")}, '{library.Id.ToString().ToUpperInvariant()}' FROM N;
                INSERT INTO Tracks (Id, Title, SearchText, SortIndex, DurationInSeconds, OwnIsCompilation, AlbumId, AudioFileId)
                    SELECT {Id("BBBBBBBB", "n")}, 'Track ' || n, '', 0, 200, 0, {Id("EEEEEEEE", "0")}, {Id("AAAAAAAA", "n")} FROM N;
                """);
        }
        _listing.For(library.LibraryPath).End.SetResult(null);
        await Queue(library, ScanTrigger.Scheduled);
        StartWorker();

        var queue = _services.GetRequiredService<IEmbeddingChannel>().GetReader();
        await Until(() => queue.Count == tracks, "every track to be queued");
    }

    [Fact]
    public async Task ScheduledScan_StaysQuietUntilCounted()
    {
        var library = await AddLibrary("/music/scheduled");
        var id = await Queue(library, ScanTrigger.Scheduled);
        StartWorker();
        var listing = _listing.For(library.LibraryPath);
        await listing.Started.Task.WaitAsync(Timeout);
        listing.Find(5);
        await Until(() => Reporter.GetProgress(id)?.FilesFound == 5, "5 files found");

        Assert.Empty(_client.Progress);
        var folder = await Folder(library);
        Assert.Null(folder.Scan);
        Assert.Null(folder.PendingScan);

        listing.End.SetResult(null);
        await Ended(id);
        Assert.All(_client.Progress, p => Assert.True(p.Counted));
    }

    [Fact]
    public async Task FailedListing_LeavesNoScanBehind()
    {
        var library = await AddLibrary("/music/unreadable");
        var waiting = await AddLibrary("/music/after");
        var id = await Queue(library);
        var afterId = await Queue(waiting);
        StartWorker();
        var listing = _listing.For(library.LibraryPath);
        await listing.Started.Task.WaitAsync(Timeout);
        listing.End.SetResult(new UnauthorizedAccessException("Access to the path is denied."));

        await Ended(id);
        Assert.Single(_client.Failed, f => f.RequestId == id);

        // The next folder still runs
        var next = _listing.For(waiting.LibraryPath);
        await next.Started.Task.WaitAsync(Timeout);
        // Asked only now: until the listing starts, the worker uses the test's one database connection
        Assert.Null((await Folder(library)).PendingScan);
        next.End.SetResult(null);
        await Ended(afterId);
        Assert.Empty(Reporter.GetActiveScans());
    }

    [Fact]
    public async Task FolderRemovedWhileWaiting_LeavesNoScanBehind()
    {
        var library = await AddLibrary("/music/removed");
        var id = await Queue(library);
        using (var scope = _services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
            await context.MusicLibraries.Where(l => l.Id == library.Id).ExecuteDeleteAsync();
        }

        StartWorker();
        await Ended(id);
        Assert.Single(_client.Failed, f => f.RequestId == id);
        Assert.False(_listing.Folders.ContainsKey(library.LibraryPath));
        Assert.Empty(Reporter.GetActiveScans());
    }

    private async Task Remove(MusicLibrary library)
    {
        using var scope = _services.CreateScope();
        var service = new LibraryService(scope.ServiceProvider.GetRequiredService<CoralDbContext>(), Channel, NullLogger<LibraryService>.Instance,
            Substitute.For<IEmbeddingService>(), null!, null!, runningScan: _running);
        Assert.True(await service.RemoveMusicFolder(library.Id));
        // Pressed twice: one removal
        Assert.True(await service.RemoveMusicFolder(library.Id));
        Assert.Null(await service.CountRemoval(library.Id));
        Assert.False(await service.RemoveMusicFolder(Guid.NewGuid()));
    }

    [Fact]
    public async Task ADriveInsideIsAway_TheFirstScanEndsWithoutListing_AndLeavesNoScanBehind()
    {
        var library = await AddLibrary("/music");
        var indexer = _services.GetRequiredService<IIndexerService>();
        indexer.TakeInFoldersInside(Arg.Any<MusicLibrary>(), Arg.Any<CancellationToken>()).Returns(true);
        var id = await Queue(library);
        StartWorker();
        await Ended(id);
        Assert.Single(_client.Completed, s => s.RequestId == id);
        Assert.Empty(Reporter.GetActiveScans());
        Assert.False(_listing.Folders.ContainsKey(library.LibraryPath));
        var folder = await Folder(library);
        Assert.Null(folder.Scan ?? folder.PendingScan);

        // The next scan, with the drive back
        indexer.TakeInFoldersInside(Arg.Any<MusicLibrary>(), Arg.Any<CancellationToken>()).Returns(false);
        var next = await Queue(library, ScanTrigger.Scheduled);
        _listing.For(library.LibraryPath).End.SetResult(null);
        await Ended(next);
        Assert.True(_listing.Folders.ContainsKey(library.LibraryPath));
    }

    [Fact]
    public async Task AHeldOrRemovedFolder_TakesNothingIn()
    {
        var held = await AddLibrary("/music", held: true);
        var removed = await AddLibrary("/other");
        await Remove(removed);
        var scans = new[] { await Queue(held), await Queue(removed) };
        StartWorker();
        foreach (var id in scans) await Ended(id);
        await _services.GetRequiredService<IIndexerService>().DidNotReceive().TakeInFoldersInside(Arg.Any<MusicLibrary>(), Arg.Any<CancellationToken>());
        // The worker's start queued the unfinished removal once more, behind these scans: it may run now, and ends too
        await Until(() => Reporter.GetActiveScans().Count == 0, "no scan to be left");
    }

    [Fact]
    public async Task FolderRemovedWhileItScans_StopsTheScan_AndGoesNext()
    {
        var library = await AddLibrary("/music/scanning");
        var id = await Queue(library);
        StartWorker();
        await _listing.For(library.LibraryPath).Started.Task.WaitAsync(Timeout);

        await Remove(library);

        await Ended(id);
        Assert.Single(_client.Failed, f => f.RequestId == id);
        await Until(() => _client.Completed.Count == 1, "the removal to end");
        await _services.GetRequiredService<IIndexerService>().Received(1).RemoveLibrary(Arg.Is<MusicLibrary>(l => l.Id == library.Id));
        Assert.Empty(Reporter.GetActiveScans());
    }

    [Fact]
    public async Task FolderRemovedWhileAnotherScans_WaitsForIt_AndAFailureMakesItOrdinaryAgain()
    {
        var other = await AddLibrary("/music/other");
        var library = await AddLibrary("/music/waits");
        await Queue(other);
        StartWorker();
        var listing = _listing.For(other.LibraryPath);
        await listing.Started.Task.WaitAsync(Timeout);
        var indexer = _services.GetRequiredService<IIndexerService>();
        indexer.RemoveLibrary(Arg.Any<MusicLibrary>()).Returns(Task.FromException(new IOException("disk full")));

        await Remove(library);
        Assert.True((await Folder(library)).Removing);
        await indexer.DidNotReceive().RemoveLibrary(Arg.Any<MusicLibrary>());

        listing.End.SetResult(null);
        await Until(() => _client.Failed.Count == 1, "the removal to fail");
        Assert.False((await Folder(library)).Removing);
    }

    /// <summary>A move that was cut off, in a folder whose drive is away: it no longer holds up the user's saves once the folder leaves.</summary>
    [Fact]
    public async Task FolderRemovedWithAMoveThatWaits_PutsTheMoveAside()
    {
        // A path of the system the test runs on: the server compares it with the paths of the move. The folder isn't there
        var gone = Path.Combine(_undoFolder, "gone");
        var library = await AddLibrary(gone);
        // As the real one: a second job for the folder finds it gone
        _services.GetRequiredService<IIndexerService>().RemoveLibrary(Arg.Any<MusicLibrary>()).Returns(async _ =>
        {
            using var scope = _services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().MusicLibraries.Where(l => l.Id == library.Id).ExecuteDeleteAsync();
        });
        var user = Guid.NewGuid();
        var move = _undo.Begin(user);
        move.Steps.Add(new TagStep { Path = Path.Combine(gone, "a.flac"), Target = Path.Combine(gone, "New", "a.flac"), TrackId = Guid.NewGuid(), Renames = true });
        _undo.Save(user, move);

        // Marked before the worker starts: it queues the removal again
        await Remove(library);
        StartWorker();
        await Until(() => _client.Completed.Count == 2, "the folder to be removed");

        Assert.Null(_undo.Read(user));
        Assert.Equal(move.Folder, Assert.Single(_undo.All(), r => !r.Record.Finished).Record.Folder);
        await _services.GetRequiredService<IIndexerService>().Received(1).RemoveLibrary(Arg.Is<MusicLibrary>(l => l.Id == library.Id));
    }

    [Fact]
    public async Task RemovalLeftByAStop_RunsAtTheStart()
    {
        var library = await AddLibrary("/music/left");
        using (var scope = _services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().MusicLibraries.ExecuteUpdateAsync(set => set.SetProperty(l => l.Removing, true));
        StartWorker();
        await Until(() => _client.Completed.Count == 1, "the removal to end");
        await _services.GetRequiredService<IIndexerService>().Received(1).RemoveLibrary(Arg.Is<MusicLibrary>(l => l.Id == library.Id));
        Assert.Empty(_listing.Folders);
    }

    [Fact]
    public async Task ScanOfAHeldFolder_EndsWithoutListing_ButTheReleaseRuns()
    {
        var library = await AddLibrary("/music/held", held: true);
        var folder = await Folder(library);
        Assert.True(folder.ScanHeld);
        Assert.Null(folder.PendingScan);

        // "Scan all folders now" while the GPU question is open: that scan ends, the hold stays
        var manual = await Queue(library, ScanTrigger.Manual);
        StartWorker();
        await Ended(manual);
        Assert.False(_listing.Folders.ContainsKey(library.LibraryPath));
        Assert.True((await Folder(library)).ScanHeld);

        // The release queues its scan before it clears the flag: that one runs
        var released = await Queue(library, releasedFromHold: true);
        var listing = _listing.For(library.LibraryPath);
        await listing.Started.Task.WaitAsync(Timeout);
        listing.End.SetResult(null);
        await Ended(released);
        Assert.Empty(Reporter.GetActiveScans());
    }

    private static async IAsyncEnumerable<IndexEvent> Regrouped(Func<int, Task>? counted, Task held)
    {
        await counted!(2);
        yield return new IndexEvent(IndexerOperation.Update, "/music/a.flac", null);
        await held;
        yield return new IndexEvent(IndexerOperation.Update, "/music/b.flac", null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]    // left by a Coral that stopped: queued again at the start
    public async Task Regroup_ShowsAsAScanOfItsFiles_AndListsNoFolder(bool afterARestart)
    {
        var library = await AddLibrary("/music/regroup");
        var held = new TaskCompletionSource();
        _services.GetRequiredService<IIndexerService>()
            .RegroupLooseFiles(Arg.Any<MusicLibrary>(), Arg.Any<Func<int, Task>?>(), Arg.Any<CancellationToken>())
            .Returns(call => Regrouped(call.Arg<Func<int, Task>?>(), held.Task));
        if (afterARestart)
        {
            using var scope = _services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().MusicLibraries
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.AlbumNamesPending, true));
        }
        else
        {
            await Channel.Queue(new ScanJob(library, ScanType.Regroup, RequestId: Guid.NewGuid()));
            Assert.Equal(ScanPhase.Waiting, (await Folder(library)).PendingScan?.Phase);
        }

        StartWorker();
        // Not over the API yet: the worker still uses the test's one database connection
        await Until(() => Reporter.GetActiveScans() is [{ ExpectedTracks: 2, TracksUpdated: 1 }], "one of two files");
        Assert.Equal(ScanPhase.Reading, (await Folder(library)).Scan?.Phase);
        held.SetResult();
        await Until(() => _client.Completed.Count == 1, "the regroup to end");

        Assert.Empty(_listing.Folders);
        Assert.Empty(Reporter.GetActiveScans());
    }

    [Fact]
    public async Task StoppedWhileListing_StopsAtOnce()
    {
        var library = await AddLibrary("/music/stopped");
        await Queue(library);
        StartWorker();
        await _listing.For(library.LibraryPath).Started.Task.WaitAsync(Timeout);

        var stopping = System.Diagnostics.Stopwatch.StartNew();
        await _stop.CancelAsync();
        await _worker!.WaitAsync(Timeout);
        Assert.True(stopping.Elapsed < TimeSpan.FromSeconds(1), $"Stopping took {stopping.Elapsed}");
    }
}
