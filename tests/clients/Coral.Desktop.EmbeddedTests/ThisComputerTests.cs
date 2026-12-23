using System.Net;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Microsoft.AspNetCore.Http.Connections;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>"Use this computer" against a real built-in server: Desktop's own API client, covers, hub and player.</summary>
[Collection(nameof(OnThisComputer))]
public class ThisComputerTests(FirstStart first)
{
    [Fact]
    public void FirstStartAsksThenOpensHomeWithTheFolder()
    {
        Assert.True(first.WelcomeShown);
        Assert.Equal(LocalProblem.InUse, first.InUseProblem);
        // Nothing was written while another Coral held the folder.
        Assert.Equal([DataFolderLock.LockFileName, DataFolderLock.ServerFileName], first.FilesWhileInUse);
        Assert.True(first.SignedInOnThisComputer);
        Assert.True(first.BuiltIn);
        Assert.Equal(UserRole.Admin, first.Owner.Role);
        Assert.False(first.Owner.HasPassword);
        Assert.NotEmpty(first.Albums);
        Assert.True(first.HomeHasAlbums);
        Assert.Equal(LibraryChoice.ThisComputer, first.Library);
        Assert.True(first.FolderFreeAfterClose);
    }

    [Fact]
    public void TheScanCardCountsTheFolderToItsLastTrack()
    {
        Assert.Equal("Scanning", first.ScanLines[0]);
        var last = first.ScanLines.Last(l => l is not null)!;
        var numbers = System.Text.RegularExpressions.Regex.Match(last, "^Scanning · ([0-9]+) of ([0-9]+) tracks$");
        Assert.True(numbers.Success, last);
        Assert.Equal(numbers.Groups[2].Value, numbers.Groups[1].Value);
        Assert.Single(first.ScanLines, l => l is null);
    }

    [Fact]
    public async Task ALaterStartOpensHomeAtOnceAndPlaysTheFile()
    {
        var app = AppShell.Create();
        var shell = app.Shell;
        try
        {
            var starting = shell.Start();
            // The window doesn't wait for the server: Home is open before the start is done.
            Assert.True(shell.IsSignedIn);
            Assert.True(shell.UsesThisComputer);
            Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            Assert.False(shell.ShowsWelcome);
            await starting;
            Assert.True(shell.OnThisComputer);
            Assert.False(shell.HasDownloads);

            // The same owner and library as on the first start.
            var api = shell.Api!;
            Assert.Equal(first.Owner.Id, (await api.Me()).Id);
            Assert.Equal(first.Albums.Select(a => a.Id).Order(), (await api.AllAlbums()).Select(a => a.Id).Order());

            // A track plays from its own file (GetLocalFile), which is in the music folder.
            var album = await api.Album(first.Albums[0].Id);
            shell.Play(album.Tracks, 0, null);
            await AppShell.Until(() => app.Engine.Opened.Count > 0, "the player to open a track");
            var opened = app.Engine.Opened[0];
            Assert.True(opened.IsFile, opened.ToString());
            Assert.StartsWith(TestFolders.Music, opened.LocalPath);
            Assert.True(File.Exists(opened.LocalPath));

            // The play is logged through the handler.
            var play = Guid.NewGuid();
            await api.LogPlay(new LogPlayRequest { Id = play, TrackId = album.Tracks[0].Id });
            Assert.Contains(await api.RecentlyPlayed(10), r => r.Id == album.Id || r.Id == album.Tracks[0].Id);
        }
        finally
        {
            await app.Close();
        }
    }

    [Fact]
    public async Task AfterQuittingTheMusicIsBackWhereItWas()
    {
        var folder = TestFolders.New("memory");
        var app = AppShell.Create();
        var memory = new PlayerMemory(app.Player, new ResumeStore(folder), () => app.Shell.LibraryKey, a => a());
        IReadOnlyList<Guid> queue;
        Guid playing;
        try
        {
            await app.Shell.Start();
            var album = (await Task.WhenAll(first.Albums.Select(a => app.Shell.Api!.Album(a.Id)))).MaxBy(a => a.Tracks.Count)!;
            app.Shell.Play(album.Tracks, 1, new PlaybackContext(PlaybackContextKind.Album, album.Id));
            await AppShell.Until(() => app.Engine.Opened.Count > 0, "the player to open a track");
            app.Player.Position = 21;
            queue = app.Player.Queue.Select(q => q.Track.Id).ToList();
            playing = app.Player.Current!.Track.Id;
        }
        finally
        {
            memory.Dispose();
            await app.Close();
        }

        var again = AppShell.Create();
        try
        {
            again.Shell.ResumeState = new ResumeStore(folder).Take();
            var starting = again.Shell.Start();
            // With the window: it doesn't wait for the server.
            Assert.Equal(playing, again.Player.Current?.Track.Id);
            Assert.True(again.Shell.NowPlaying.ShowsBar);
            await starting;
            Assert.Equal(queue, again.Player.Queue.Select(q => q.Track.Id));
            Assert.Equal(21, again.Player.Position);
            Assert.True(again.Player.Paused);
            Assert.Empty(again.Engine.Opened);

            again.Player.Toggle();
            await AppShell.Until(() => again.Engine.Opened.Count > 0, "the player to open the track");
            Assert.True(again.Engine.Opened[0].IsFile);
        }
        finally
        {
            await again.Close();
        }
    }

    [Fact]
    public async Task ATrackThatLeftTheLibraryLeavesTheQueue()
    {
        var app = AppShell.Create();
        try
        {
            await app.Shell.Start();
            var real = (await app.Shell.Api!.Album(first.Albums[0].Id)).Tracks[0];
            var gone = real with { Id = Guid.NewGuid(), Title = "Gone" };
            var state = new PlayerState([new QueueItem(gone, null), new QueueItem(real, null)], 0, false, 60, false, null, RepeatMode.Off, false, null, null);
            await app.Close();

            app = AppShell.Create();
            app.Shell.ResumeState = new ResumeState(null, state, ThisComputer.Base.Host);
            await app.Shell.Start();
            await AppShell.Until(() => app.Player.Current?.Track.Id == real.Id, "the missing track to go");
            Assert.Single(app.Player.Queue);
            Assert.True(app.Player.Paused);
            Assert.Equal(0, app.Player.Position);
        }
        finally
        {
            await app.Close();
        }
    }

    [Fact]
    public async Task AnotherLibrarysMusicIsNeverShown()
    {
        var app = AppShell.Create();
        try
        {
            await app.Shell.Start();
            var track = (await app.Shell.Api!.Album(first.Albums[0].Id)).Tracks[0];
            await app.Close();

            app = AppShell.Create();
            app.Shell.ResumeState = new ResumeState(null,
                new PlayerState([new QueueItem(track, null)], 0, false, 5, false, null, RepeatMode.Off, false, null, null), "another library");
            await app.Shell.Start();
            Assert.Null(app.Player.Current);
        }
        finally
        {
            await app.Close();
        }
    }

    [Fact]
    public async Task CoversComeThroughTheHandler()
    {
        await using var local = Library.NewLocal();
        Assert.True((await local.Start()).Ok);
        await local.SignIn();
        var api = Library.Api(local);
        var withCover = (await api.AllAlbums()).FirstOrDefault(a => a.Artworks is not null);
        Assert.NotNull(withCover);
        var images = new ImageStore();
        images.UseThisComputer(local.Handler);
        var url = api.Resolve(withCover.Artworks!.Small)!;
        Assert.True(ThisComputer.IsBase(url));
        var bytes = await images.Bytes(url);
        Assert.True(bytes.Length > 100);
    }

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.ServerSentEvents)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task ThePlaybackHubConnects(HttpTransportType transport)
    {
        await using var local = Library.NewLocal();
        Assert.True((await local.Start()).Ok);
        var login = await local.SignIn();
        var api = Library.Api(local);
        await using var hub = new SignalRPlaybackHub(ThisComputer.Base, api.HubToken, local) { Transports = transport };
        var events = new HubEvents();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await hub.Start(events, timeout.Token);
        var snapshot = await hub.Register(canPlay: true, supportsVolume: true);
        Assert.NotNull(snapshot);
        await AppShell.Until(() => events.Devices.Any(d => d.Id == login.DeviceId), "this device in DevicesChanged", 10);
    }

    [Fact]
    public async Task ClosingFreesTheFolderAndAStartAgainKeepsEverything()
    {
        Guid owner;
        Guid device;
        await using (var local = Library.NewLocal())
        {
            Assert.True((await local.Start()).Ok);
            var login = await local.SignIn();
            owner = login.User.Id;
            device = login.DeviceId;
            Assert.Equal(DataFolderHolderKind.Embedded, DataFolderLock.ReadHolder(TestFolders.Data)?.Kind);
        }
        // Closed: the folder is free, and no server file is left.
        DataFolderLock.Acquire(TestFolders.Data).Dispose();
        Assert.Null(DataFolderLock.ReadHolder(TestFolders.Data));

        await using (var local = Library.NewLocal())
        {
            Assert.True((await local.Start()).Ok);
            local.DeviceId = device;
            var again = await local.SignIn();
            Assert.Equal(owner, again.User.Id);
            Assert.Equal(device, again.DeviceId);
            Assert.Equal(first.Albums.Count, (await Library.Api(local).AllAlbums()).Count);
        }
    }

    [Fact]
    public async Task AFailedStartFailsRequestsAsUnreachable()
    {
        using var other = DataFolderLock.Acquire(TestFolders.Data);
        await using var local = Library.NewLocal();
        Assert.Equal(LocalProblem.InUse, (await local.Start()).Problem);
        var api = new CoralApi(ThisComputer.Base, new Tokens("x", null), _ => { }, () => { }, handler: local.Handler);
        var e = await Assert.ThrowsAsync<CoralApiException>(() => api.Me());
        Assert.True(e.Unreachable);
    }

    [Fact]
    public async Task NoNetworkPortIsOpened()
    {
        if (!OperatingSystem.IsLinux()) return; // /proc: Linux only
        var before = ListeningSockets.OfThisProcess();
        await using var local = Library.NewLocal();
        Assert.True((await local.Start()).Ok);
        var login = await local.SignIn();
        var api = Library.Api(local);
        await api.ScanAll();
        await api.AllAlbums();
        await using var hub = new SignalRPlaybackHub(ThisComputer.Base, api.HubToken, local);
        await hub.Start(new HubEvents());
        await hub.Register(true, true);
        Assert.Equal(before, ListeningSockets.OfThisProcess());
        Assert.Empty(DataFolderLock.ReadHolder(TestFolders.Data)!.Addresses);
    }

    private sealed class HubEvents : IPlaybackHubEvents
    {
        public volatile IReadOnlyList<PlaybackDeviceDto> Devices = [];
        public void DevicesChanged(IReadOnlyList<PlaybackDeviceDto> devices) => Devices = devices;
        public void StateChanged(PlaybackStateDto state) { }
        public void QueueChanged(PlaybackQueueDto queue) { }
        public void ExecuteCommand(PlaybackCommandDto command) { }
        public void TakeOver(TakeOverDto takeOver) { }
        public void Stop() { }
        public void TransferFailed(TransferFailedDto failure) { }
        public void Problem(PlaybackProblemDto problem) { }
        public void Reconnected() { }
        public void Disconnected(Exception? error) { }
    }
}

/// <summary>The TCP sockets this process listens on (Linux): the inodes of its open sockets in /proc/net/tcp(6) with state LISTEN.</summary>
internal static class ListeningSockets
{
    public static List<string> OfThisProcess()
    {
        var own = new HashSet<string>();
        foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            try
            {
                if (new FileInfo(fd).LinkTarget is { } target && target.StartsWith("socket:[")) own.Add(target[8..^1]);
            }
            catch (IOException) { }
        }
        var listening = new List<string>();
        foreach (var table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            if (!File.Exists(table)) continue;
            foreach (var line in File.ReadLines(table).Skip(1))
            {
                var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                // st 0A is LISTEN; column 9 is the inode
                if (cols.Length > 9 && cols[3] == "0A" && own.Contains(cols[9])) listening.Add($"{cols[1]} ({table})");
            }
        }
        listening.Sort();
        return listening;
    }
}
