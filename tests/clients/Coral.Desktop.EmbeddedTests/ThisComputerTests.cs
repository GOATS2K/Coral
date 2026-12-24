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
        // "Waiting to scan" from the add (the server tells of the queued scan), or "Scanning", or numbers when the first
        // tracks were in before the app heard of the scan. FolderScanViewTests checks each text.
        Assert.True(first.ScanLines[0] is "Waiting to scan" || first.ScanLines[0]!.StartsWith("Scanning"), first.ScanLines[0]);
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
            // The GPU files need a restart of the app itself: its server is in it.
            Assert.True(((IServerRestartHost)shell).ServerIsInThisApp);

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

    /// <summary>
    /// Task 473: signed in to a server that is gone, Settings opens, its Library switches to the built-in server with
    /// nothing sent to the old one, and back again keeps the server's session.
    /// </summary>
    [Fact]
    public async Task FromAServerThatIsGoneToThisComputerAndBack()
    {
        var prefsFile = Path.Combine(AppShell.AppData, "prefs.json");
        var before = File.ReadAllText(prefsFile);
        var prefs = new PreferencesStore(AppShell.AppData);
        var sessions = new SessionStore(AppShell.AppData);
        // A port with nothing on it.
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var gone = new StoredSession($"127.0.0.1:{port}", "jp", Guid.NewGuid(), "access", "refresh");
        prefs.Save(prefs.Load() with { Library = LibraryChoice.Server, Server = gone.Server });
        sessions.Save(gone);
        var app = AppShell.Create();
        var shell = app.Shell;
        try
        {
            await shell.Start();
            Assert.False(shell.UsesThisComputer);
            Assert.Equal(new Uri($"http://{gone.Server}/"), shell.Api!.Base);

            // Settings opens and works; its server rows wait for the server.
            var settings = new SettingsPageViewModel(shell);
            shell.Navigate(settings);
            await settings.EnsureLoaded();
            Assert.True(settings.ShowContent);
            await settings.Extras;
            Assert.Equal(ServerRowsState.Unavailable, settings.ServerRows);
            Assert.False(settings.ServerRowsEnabled);
            Assert.True(shell.Offline);

            // Library › This computer.
            settings.LibraryMenu().Single(m => m.Label == "This computer").Pick!();
            Assert.Equal(LibraryChoice.ThisComputer, prefs.Load().Library);
            await AppShell.Until(() => shell is { UsesThisComputer: true, OnThisComputer: true, ShowsWelcome: false }, "the built-in server");
            Assert.Equal(ThisComputer.Base, shell.Api!.Base);
            Assert.Equal(first.Owner.Id, (await shell.Api.Me()).Id);
            Assert.False(shell.Offline);
            Assert.Equal(gone, sessions.Load());

            // Settings › Library › A Coral server: the saved session again, still gone.
            var again = new SettingsPageViewModel(shell);
            shell.Navigate(again);
            await again.EnsureLoaded();
            Assert.Equal("This computer", again.Library);
            again.LibraryMenu().Single(m => m.Label == "A Coral server").Pick!();
            await AppShell.Until(() => shell is { UsesThisComputer: false, IsSignedIn: true }, "the server's session");
            Assert.Equal(new Uri($"http://{gone.Server}/"), shell.Api!.Base);
            Assert.Equal(LibraryChoice.Server, prefs.Load().Library);
        }
        finally
        {
            await app.Close();
            sessions.Save(null);
            File.WriteAllText(prefsFile, before);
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
