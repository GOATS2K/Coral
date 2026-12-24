using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views.Controls;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// A folder's scan from the add to the end: its row in Settings › Music folders and Home's scan card. A scan the
/// server queued, held for the GPU answer, listing or reading always shows, and Home never offers "Add your music"
/// meanwhile. With CORAL_VIEW_OUT set, each state is saved as a PNG.
/// </summary>
/// <remarks>
/// Runs with no other test: it changes static wait times (FolderScans.OlderServerWait, WatchEvery, ScanPoll) that the
/// pages of other tests read too, like SetupTests.
/// </remarks>
[Collection(nameof(FolderScanViewTests))]
[CollectionDefinition(nameof(FolderScanViewTests), DisableParallelization = true)]
public class FolderScanViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    private sealed class FakeLibraryHub : ILibraryHub
    {
        public ILibraryHubEvents Events { get; private set; } = null!;
        public Task Start(ILibraryHubEvents events, CancellationToken ct = default)
        {
            Events = events;
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>The server: its folders as api/music-folders answers them, and its albums.</summary>
    private sealed class Server
    {
        public MusicFolderDto Folder = new()
        {
            Id = Guid.NewGuid(), Path = "/srv/music", TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch, ScanHeld = false,
        };
        public readonly List<SimpleAlbumDto> Albums = [];
        public bool HasFolder;
        public readonly Guid RequestId = Guid.NewGuid();

        public ScanJobProgress Scan(ScanPhase? phase, int found = 0, int expected = 0, int done = 0,
            ScanTrigger trigger = ScanTrigger.LibraryAdded) => new()
        {
            RequestId = RequestId, LibraryId = Folder.Id, LibraryName = Folder.Path, ExpectedTracks = expected,
            TracksAdded = done, TracksUpdated = 0, TracksDeleted = 0, TracksSkipped = 0, EmbeddingsCompleted = 0,
            StartedAt = DateTimeOffset.UnixEpoch, IsFailed = false, Phase = phase, FilesFound = phase is null ? null : found,
            Trigger = phase is null ? null : trigger,
        };

        /// <summary>The hub's event for the same moment.</summary>
        public ScanProgress Event(ScanPhase phase, int found = 0, int expected = 0, int done = 0,
            ScanTrigger trigger = ScanTrigger.LibraryAdded) => ScanProgress.From(Scan(phase, found, expected, done, trigger));

        public void Set(Func<MusicFolderDto, MusicFolderDto> change) => Folder = change(Folder);
    }

    private static ICoralApi Api(Server server)
    {
        var api = Make.Api(admin: true);
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(_ =>
            Task.FromResult<IReadOnlyList<MusicFolderDto>>(server.HasFolder ? [server.Folder] : []));
        api.AddMusicFolder(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            server.HasFolder = true;
            return Task.FromResult(server.Folder);
        });
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(_ => server.Albums.ToList());
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(_ => server.Albums.ToList());
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RecentlyPlayedDto>>([]));
        return api;
    }

    private static SimpleAlbumDto Album(string name) => new()
    {
        Id = Guid.NewGuid(), Name = name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
    };

    private static Task Until(Func<bool> done, string what) => Pump(done, TimeSpan.FromSeconds(5), what);

    private static async Task Pump(Func<bool> done, TimeSpan max, string? what = null)
    {
        var end = DateTime.UtcNow + max;
        while (!done() && DateTime.UtcNow < end)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (what is not null) Assert.True(done(), $"Timed out waiting for {what}");
    }

    private static async Task Save(Window window, string name)
    {
        if (Dir is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        window.CaptureRenderedFrame()?.Save(System.IO.Path.Combine(dir, name));
    }

    private static Border Card(Window window) =>
        window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ScanCard");

    /// <summary>The card's line, or null when it doesn't show (or Home's view isn't up yet).</summary>
    private static string? CardLine(Window window) =>
        window.GetVisualDescendants().OfType<Border>().SingleOrDefault(b => b.Name == "ScanCard") is { IsEffectivelyVisible: true } card
        ? card.GetVisualDescendants().OfType<TextBlock>().Single().Text
        : null;

    private static bool SpinnerShows(Window window) =>
        Card(window).GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "ScanSpinner").IsEffectivelyVisible;

    private static bool RingShows(Window window) =>
        Card(window).GetVisualDescendants().OfType<ProgressRing>().Single().IsEffectivelyVisible;

    private static bool AddYourMusicShows(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Add your music" && t.IsEffectivelyVisible);

    [AvaloniaFact]
    public async Task TheRowRightAfterAdd_ThenEachStateOfTheScan()
    {
        MusicFoldersPageViewModel.WatchEvery = TimeSpan.FromMilliseconds(20);
        var server = new Server();
        // The server queued the scan; its worker hasn't taken it yet
        server.Set(f => f with { PendingScan = server.Scan(ScanPhase.Waiting) });
        var ui = await ViewShell.Create(Api(server), name: "folder-scan-row");
        var window = ui.Window();
        try
        {
            var page = new MusicFoldersPageViewModel(ui.Shell);
            ui.Shell.Navigate(page);
            await Until(() => !page.IsLoading, "the page");
            page.NewPath = "/srv/music";
            await page.AddCommand.ExecuteAsync(null);
            var row = () => Assert.Single(page.Folders).Detail;
            Assert.Equal("Waiting to scan", row());
            await Save(window, "folder-row-waiting.png");

            (string Detail, Func<MusicFolderDto, MusicFolderDto> Change, string Png)[] states =
            [
                ("Scanning", f => f with { PendingScan = server.Scan(ScanPhase.Listing) }, "folder-row-listing.png"),
                ($"Scanning · {12_400:N0} files found", f => f with { PendingScan = server.Scan(ScanPhase.Listing, found: 12_400) }, "folder-row-files-found.png"),
                ($"Scanning · {3_240:N0} of {8_300:N0}", f => f with { PendingScan = null, Scan = server.Scan(ScanPhase.Reading, expected: 8_300, done: 3_240) }, "folder-row-reading.png"),
                ($"{8_300:N0} tracks", f => f with { Scan = null, TrackCount = 8_300 }, "folder-row-done.png"),
            ];
            foreach (var (detail, change, png) in states)
            {
                server.Set(change);
                await Until(() => row() == detail, detail);
                await Save(window, png);
            }
        }
        finally
        {
            window.Close();
            MusicFoldersPageViewModel.WatchEvery = TimeSpan.FromSeconds(2);
        }
    }

    [AvaloniaFact]
    public async Task AHeldFolderReadsWaitingToScan()
    {
        var server = new Server();
        server.HasFolder = true;
        server.Set(f => f with { ScanHeld = true });
        var ui = await ViewShell.Create(Api(server), name: "folder-scan-held");
        var page = new MusicFoldersPageViewModel(ui.Shell);
        ui.Shell.Navigate(page);
        await Until(() => !page.IsLoading, "the page");
        Assert.Equal("Waiting to scan", Assert.Single(page.Folders).Detail);
    }

    [AvaloniaFact]
    public async Task AnOlderServersRow_LeavesZeroTracks_WhenTheHubTellsOfTheScan()
    {
        MusicFoldersPageViewModel.WatchEvery = TimeSpan.FromMilliseconds(20);
        FolderScans.OlderServerWait = TimeSpan.Zero;   // only the hub's event moves it
        var server = new Server();
        // No scanHeld, no pendingScan: the add's answer of a server before them
        server.Set(f => f with { ScanHeld = null });
        var ui = await ViewShell.Create(Api(server), name: "folder-scan-older");
        var hub = new FakeLibraryHub();
        await ui.Shell.ListenToLibrary(hub);
        try
        {
            var page = new MusicFoldersPageViewModel(ui.Shell);
            ui.Shell.Navigate(page);
            await Until(() => !page.IsLoading, "the page");
            page.NewPath = "/srv/music";
            await page.AddCommand.ExecuteAsync(null);
            Assert.Equal("0 tracks", Assert.Single(page.Folders).Detail);

            // Counted: the older server lists the scan now, and sends the count
            server.Set(f => f with { Scan = server.Scan(null, expected: 120) });
            hub.Events.ScanMoved(new ScanProgress(server.RequestId, Counted: true, ExpectedTracks: 120));
            await Until(() => page.Folders[0].Detail == "Scanning · 0 of 120", "the counted scan");
        }
        finally
        {
            MusicFoldersPageViewModel.WatchEvery = TimeSpan.FromSeconds(2);
            FolderScans.OlderServerWait = TimeSpan.FromSeconds(30);
        }
    }

    /// <summary>
    /// The beta report: the scan is held while the GPU files download (minutes). Home said "Add your music" after
    /// 30 s. Now it shows "Waiting to scan" for as long as the hold lasts, then follows the scan to the first albums.
    /// The shell starts from nothing, as after the app restarts.
    /// </summary>
    [AvaloniaFact]
    public async Task HomeWhileTheScanIsHeld_ThenTheScan_ThenTheAlbums()
    {
        var poll = HomePageViewModel.ScanPoll;
        HomePageViewModel.ScanPoll = TimeSpan.FromMilliseconds(20);
        var server = new Server { HasFolder = true };
        server.Set(f => f with { ScanHeld = true });
        var api = Api(server);
        var ui = await ViewShell.Create(api, name: "folder-scan-home-held");
        var hub = new FakeLibraryHub();
        await ui.Shell.ListenToLibrary(hub);
        var window = ui.Window();
        try
        {
            ui.Shell.GoHomeCommand.Execute(null);
            var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
            await Until(() => CardLine(window) == "Waiting to scan", "Waiting to scan");
            Assert.True(SpinnerShows(window));
            Assert.False(RingShows(window));
            Assert.False(AddYourMusicShows(window));
            await Save(window, "home-scan-held.png");

            // Many reads of the folders later (the download takes minutes): still waiting, never "Add your music"
            var reads = api.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ICoralApi.MusicFolders));
            await Pump(() => api.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ICoralApi.MusicFolders)) > reads + 30,
                TimeSpan.FromSeconds(5), "30 more reads");
            Assert.Equal("Waiting to scan", CardLine(window));
            Assert.False(AddYourMusicShows(window));
            Assert.False(home.ShowAddMusic);

            // The answer: the hold ends and the scan is queued, then listed, then read
            server.Set(f => f with { ScanHeld = false, PendingScan = server.Scan(ScanPhase.Waiting) });
            hub.Events.ScanMoved(server.Event(ScanPhase.Waiting));
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            Assert.Equal("Waiting to scan", CardLine(window));

            server.Set(f => f with { PendingScan = server.Scan(ScanPhase.Listing) });
            hub.Events.ScanMoved(server.Event(ScanPhase.Listing));
            await Until(() => CardLine(window) == "Scanning", "Scanning");
            Assert.True(SpinnerShows(window));
            await Save(window, "home-scan-listing.png");

            server.Set(f => f with { PendingScan = server.Scan(ScanPhase.Listing, found: 12_400) });
            hub.Events.ScanMoved(server.Event(ScanPhase.Listing, found: 12_400));
            await Until(() => CardLine(window) == $"Scanning · {12_400:N0} files found", "files found");
            Assert.True(SpinnerShows(window));
            Assert.False(AddYourMusicShows(window));
            await Save(window, "home-scan-files-found.png");

            server.Set(f => f with { PendingScan = null, Scan = server.Scan(ScanPhase.Reading, expected: 8_300, done: 3_240) });
            hub.Events.ScanMoved(server.Event(ScanPhase.Reading, expected: 8_300, done: 3_240));
            await Until(() => CardLine(window) == $"Scanning · {3_240:N0} of {8_300:N0} tracks", "n of m tracks");
            Assert.True(RingShows(window));
            Assert.False(SpinnerShows(window));
            await Save(window, "home-scan-reading.png");

            // The first albums are saved: Home shows them
            server.Albums.Add(Album("First"));
            await Until(() => home.Sections.Count > 0 && !home.NoMusic, "the albums");
            Assert.False(AddYourMusicShows(window));
        }
        finally
        {
            window.Close();
            HomePageViewModel.ScanPoll = poll;
        }
    }

    /// <summary>
    /// The restart after the GPU download, with the app open: the server is away for a while (every read fails), then
    /// answers the folder held (before its start releases it), then waiting, then scanning. Home shows "Waiting to scan"
    /// through it, then the scan, and never "Add your music".
    /// </summary>
    [AvaloniaFact]
    public async Task HomeThroughTheRestartAfterTheDownload()
    {
        var poll = HomePageViewModel.ScanPoll;
        HomePageViewModel.ScanPoll = TimeSpan.FromMilliseconds(20);
        var server = new Server { HasFolder = true };
        server.Set(f => f with { ScanHeld = true });
        var away = false;
        var api = Api(server);
        var unreachable = CoralApiException.UnreachableServer(new HttpRequestException("connection refused"));
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(_ => away
            ? Task.FromException<IReadOnlyList<MusicFolderDto>>(unreachable)
            : Task.FromResult<IReadOnlyList<MusicFolderDto>>([server.Folder]));
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(_ => away
            ? Task.FromException<IReadOnlyList<SimpleAlbumDto>>(unreachable)
            : Task.FromResult<IReadOnlyList<SimpleAlbumDto>>(server.Albums.ToList()));
        var ui = await ViewShell.Create(api, name: "folder-scan-home-restart");
        var hub = new FakeLibraryHub();
        await ui.Shell.ListenToLibrary(hub);
        var host = (IServerRestartHost)ui.Shell;
        var window = ui.Window();
        try
        {
            ui.Shell.GoHomeCommand.Execute(null);
            var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
            await Until(() => CardLine(window) == "Waiting to scan", "Waiting to scan");

            // Restart: the server is away for many of Home's reads
            host.RestartStarted();
            away = true;
            var calls = () => api.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ICoralApi.MusicFolders));
            var reads = calls();
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Assert.Equal("Waiting to scan", CardLine(window));
            Assert.False(AddYourMusicShows(window));

            // Back: the folder is still held until the start releases it
            away = false;
            host.RestartEnded(back: true);
            await Pump(() => calls() > reads + 3, TimeSpan.FromSeconds(5), "Home reads the folders again");
            Assert.Equal("Waiting to scan", CardLine(window));
            Assert.False(AddYourMusicShows(window));

            // Released and queued: no hub event yet, the folders tell
            server.Set(f => f with { ScanHeld = false, PendingScan = server.Scan(ScanPhase.Waiting) });
            await Pump(() => calls() > reads + 6, TimeSpan.FromSeconds(5), "more reads");
            Assert.Equal("Waiting to scan", CardLine(window));

            server.Set(f => f with { PendingScan = server.Scan(ScanPhase.Listing, found: 900) });
            hub.Events.ScanMoved(server.Event(ScanPhase.Listing, found: 900));
            await Until(() => CardLine(window) == "Scanning · 900 files found", "files found");
            Assert.False(AddYourMusicShows(window));

            server.Albums.Add(Album("First"));
            await Until(() => home.Sections.Count > 0 && !home.NoMusic, "the albums");
            Assert.False(AddYourMusicShows(window));
        }
        finally
        {
            window.Close();
            HomePageViewModel.ScanPoll = poll;
        }
    }

    /// <summary>
    /// The second beta report: Home loaded before any scan was known and said "Add your music"; the card came later,
    /// above the empty state. A scan that starts after Home loaded (here "Scan all folders now" from another client)
    /// takes the empty state's place, and Home follows it.
    /// </summary>
    [AvaloniaFact]
    public async Task HomeWithNoMusic_FollowsAScanThatStartsLater()
    {
        var poll = HomePageViewModel.ScanPoll;
        HomePageViewModel.ScanPoll = TimeSpan.FromMilliseconds(20);
        var server = new Server { HasFolder = true };
        var ui = await ViewShell.Create(Api(server), name: "folder-scan-home-later");
        var hub = new FakeLibraryHub();
        await ui.Shell.ListenToLibrary(hub);
        var window = ui.Window();
        try
        {
            ui.Shell.GoHomeCommand.Execute(null);
            var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
            await Until(() => AddYourMusicShows(window), "Add your music");
            Assert.Null(CardLine(window));

            server.Set(f => f with { PendingScan = server.Scan(ScanPhase.Listing, found: 40, trigger: ScanTrigger.Manual) });
            hub.Events.ScanMoved(server.Event(ScanPhase.Listing, found: 40, trigger: ScanTrigger.Manual));
            await Until(() => CardLine(window) == "Scanning · 40 files found", "the card");
            Assert.False(AddYourMusicShows(window));
            await Save(window, "home-scan-later.png");

            server.Albums.Add(Album("First"));
            await Until(() => home.Sections.Count > 0 && !home.NoMusic, "the albums");
        }
        finally
        {
            window.Close();
            HomePageViewModel.ScanPoll = poll;
        }
    }

    [Fact]
    public void TheCardsTexts()
    {
        var scans = new LibraryScans();
        var id = Guid.NewGuid();
        scans.Moved(new ScanProgress(id, Phase: ScanPhase.Waiting, Trigger: ScanTrigger.LibraryAdded));
        Assert.Equal("Waiting to scan", scans.Line);
        Assert.False(scans.HasTotal);
        scans.Moved(new ScanProgress(id, Phase: ScanPhase.Listing, Trigger: ScanTrigger.LibraryAdded));
        Assert.Equal("Scanning", scans.Line);
        scans.Moved(new ScanProgress(id, Phase: ScanPhase.Listing, FilesFound: 12_400, Trigger: ScanTrigger.LibraryAdded));
        Assert.Equal($"Scanning · {12_400:N0} files found", scans.Line);
        Assert.False(scans.HasTotal);
        scans.Moved(new ScanProgress(id, Counted: true, ExpectedTracks: 8_300, TracksAdded: 3_240, Phase: ScanPhase.Reading,
            FilesFound: 8_300, Trigger: ScanTrigger.LibraryAdded));
        Assert.Equal($"Scanning · {3_240:N0} of {8_300:N0} tracks", scans.Line);
        Assert.True(scans.HasTotal);

        // A second folder waits meanwhile: the first one's numbers stay
        scans.Moved(new ScanProgress(Guid.NewGuid(), Phase: ScanPhase.Waiting, Trigger: ScanTrigger.LibraryAdded));
        Assert.Equal($"Scanning · {3_240:N0} of {8_300:N0} tracks", scans.Line);
    }

    [Fact]
    public void ARescanWithNothingNew_ShowsNoCard()
    {
        var scans = new LibraryScans();
        var id = Guid.NewGuid();
        scans.Moved(new ScanProgress(id, Phase: ScanPhase.Waiting, Trigger: ScanTrigger.Manual));
        scans.Moved(new ScanProgress(id, Phase: ScanPhase.Listing, Trigger: ScanTrigger.Manual));
        scans.Moved(new ScanProgress(id, Counted: true, Phase: ScanPhase.Reading, Trigger: ScanTrigger.Manual));
        Assert.Null(scans.Line);

        // One with new files shows once it found them
        var other = Guid.NewGuid();
        scans.Moved(new ScanProgress(other, Phase: ScanPhase.Listing, FilesFound: 3, Trigger: ScanTrigger.Manual));
        Assert.Equal("Scanning · 3 files found", scans.Line);
    }

    [Fact]
    public async Task AHeldFolderLeavesTheCard_WhenHomeNoLongerReadsTheFolders()
    {
        var scans = new LibraryScans { Linger = TimeSpan.FromMilliseconds(10) };
        scans.Folders([new MusicFolderDto
        {
            Id = Guid.NewGuid(), Path = "/srv/music", TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch, ScanHeld = true,
        }]);
        Assert.Equal("Waiting to scan", scans.Line);
        scans.ForgetFolders();
        for (var i = 0; i < 100 && scans.Line is not null; i++) await Task.Delay(20);
        Assert.Null(scans.Line);
    }

    private static MusicFolderDto Listed(ScanJobProgress? pending) => new()
    {
        Id = pending?.LibraryId ?? Guid.NewGuid(), Path = "/srv/music", TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch,
        ScanHeld = false, PendingScan = pending,
    };

    private static async Task Gone(LibraryScans scans)
    {
        for (var i = 0; i < 100 && scans.Line is not null; i++) await Task.Delay(20);
        Assert.Null(scans.Line);
    }

    [Fact]
    public async Task AScanTheHubEnded_IsNotBroughtBackByAnOlderFolderRead()
    {
        var scans = new LibraryScans { Linger = TimeSpan.FromMilliseconds(10) };
        var server = new Server();
        var waiting = server.Scan(ScanPhase.Waiting);
        scans.Moved(server.Event(ScanPhase.Waiting));
        Assert.Equal("Waiting to scan", scans.Line);

        // A short scan (an empty folder): its end comes first, then a folder read made just before it
        scans.Ended(server.RequestId);
        scans.Folders([Listed(waiting)]);
        await Gone(scans);
        scans.Folders([Listed(waiting)]);
        Assert.Null(scans.Line);
    }

    [Fact]
    public async Task AScanOnlyTheFoldersListed_GoesWhenTheyNoLongerListIt()
    {
        // No hub: Home's folder reads are all the card knows
        var scans = new LibraryScans { Linger = TimeSpan.FromMilliseconds(10) };
        var server = new Server();
        scans.Folders([Listed(server.Scan(ScanPhase.Waiting))]);
        Assert.Equal("Waiting to scan", scans.Line);

        // Removed while it waited, or failed: the next read lists no scan
        scans.Folders([Listed(null)]);
        await Gone(scans);

        scans.Folders([Listed(server.Scan(ScanPhase.Listing, found: 5))]);
        Assert.Equal("Scanning · 5 files found", scans.Line);
        scans.ForgetFolders();
        await Gone(scans);
    }

    [Fact]
    public void TheFileWatchersScansShowNoCard()
    {
        var scans = new LibraryScans();
        scans.Moved(new ScanProgress(Guid.NewGuid(), FromFileWatcher: true, Phase: ScanPhase.Listing, FilesFound: 2,
            Trigger: ScanTrigger.FileSystemEvent));
        Assert.Null(scans.Line);
    }
}
