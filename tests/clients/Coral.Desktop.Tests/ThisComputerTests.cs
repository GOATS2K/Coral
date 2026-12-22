using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>"Use this computer" without a server: the handler, the shell's choices, and what the library shows.</summary>
public class ThisComputerTests
{
    private readonly string _folder = TestTemp.Dir("this-computer").FullName;

    /// <summary>A ThisComputer whose built-in server never starts here: the start ends as <paramref name="problem"/>.</summary>
    private static ThisComputer Failing(TaskCompletionSource? gate = null, LocalProblem problem = LocalProblem.InUse) => new(new ThisComputerOptions
    {
        StartEmbedded = async _ =>
        {
            if (gate is not null) await gate.Task;
            if (problem == LocalProblem.InUse) throw new DataFolderInUseException("/data", null);
            throw new InvalidOperationException("broken");
        },
        FindRunning = (_, _) => Task.FromResult<Coral.Api.RunningCoral?>(null),
    });

    private (ShellViewModel Shell, PreferencesStore Prefs) NewShell(ThisComputer? local)
    {
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        var prefs = new PreferencesStore(_folder);
        shell = new ShellViewModel(player, new SessionStore(_folder), null, prefs, thisComputer: local);
        return (shell, prefs);
    }

    [Fact]
    public async Task RequestsWaitForTheStartAndFailAsUnreachableWhenItFails()
    {
        var gate = new TaskCompletionSource();
        await using var local = Failing(gate);
        var api = new CoralApi(ThisComputer.Base, new Tokens("t", null), _ => { }, () => { }, handler: local.Handler);
        var me = api.Me();
        var start = local.Start();
        await Task.Delay(100);
        Assert.False(me.IsCompleted);
        gate.SetResult();
        Assert.Equal(LocalProblem.InUse, (await start).Problem);
        Assert.True((await Assert.ThrowsAsync<CoralApiException>(() => me)).Unreachable);
        Assert.Null(local.Current);
    }

    [Fact]
    public async Task AFailedStartSaysWhy()
    {
        await using var local = Failing(problem: LocalProblem.StartFailed);
        Assert.Equal(LocalProblem.StartFailed, (await local.Start()).Problem);
    }

    [Fact]
    public void RequestsKeepTheirPathOnTheServer()
    {
        var uri = new Uri(ThisComputer.Base, "api/albums?limit=5");
        Assert.Equal("http://127.0.0.1:5000/api/albums?limit=5", ThisComputer.Rebase(uri, new Uri("http://127.0.0.1:5000/")).ToString());
        Assert.Equal("ws://localhost/hubs/playback?id=1",
            ThisComputer.Rebase(new Uri("ws://this-computer.coral.invalid/hubs/playback?id=1"), new Uri("http://localhost/"), webSocket: true).ToString());
    }

    [Fact]
    public void TheLibraryOnThisComputerHasNoDownloads()
    {
        Assert.True(LocalServer.IsLocal(ThisComputer.Base));
        Assert.True(ThisComputer.IsBase(new Uri(ThisComputer.Base, "api/Artwork?albumId=1")));
    }

    [Fact]
    public async Task TheFirstStartAsksWhereTheMusicIs()
    {
        await using var local = Failing();
        var (shell, _) = NewShell(local);
        await shell.Start();
        Assert.True(shell.ShowsWelcome);
        Assert.False(shell.ShowsSignIn);

        // Use this computer: the start fails, and the page says why.
        await shell.Welcome!.UseThisComputerCommand.ExecuteAsync(null);
        Assert.Equal(LocalProblem.InUse, shell.Welcome!.Problem);
        Assert.Equal("Coral is already open", shell.Welcome.ProblemTitle);
        Assert.False(shell.Welcome.Starting);

        // Connect to a server: today's sign-in page.
        await shell.Welcome.ConnectToServerCommand.ExecuteAsync(null);
        Assert.False(shell.ShowsWelcome);
        Assert.True(shell.ShowsSignIn);

        // And back from it.
        shell.SignIn.UseThisComputerCommand.Execute(null);
        Assert.True(shell.ShowsWelcome);
    }

    [Fact]
    public async Task AUserOfAServerSeesTheSignInPage()
    {
        await using var local = Failing();
        var (shell, prefs) = NewShell(local);
        prefs.Save(new Preferences(Server: "saturn:5031"));
        var (again, _) = NewShell(local);
        await again.Start();
        Assert.False(again.ShowsWelcome);
        Assert.True(again.ShowsSignIn);
        Assert.Equal("saturn:5031", again.SignIn.Server);
    }

    [Fact]
    public async Task ALaterStartThatFailsShowsTheProblemOverHome()
    {
        await using var local = Failing(problem: LocalProblem.StartFailed);
        var (shell, prefs) = NewShell(local);
        prefs.Save(new Preferences(Library: LibraryChoice.ThisComputer, ThisComputerDevice: Guid.NewGuid(), ThisComputerOwner: "jp"));
        var (again, _) = NewShell(local);
        await again.Start();
        Assert.True(again.IsSignedIn);
        Assert.True(again.UsesThisComputer);
        Assert.Equal(LocalProblem.StartFailed, again.Welcome?.Problem);
        Assert.Equal("Coral can’t start", again.Welcome!.ProblemTitle);
    }

    [Fact]
    public async Task SwitchingToAServerDeletesNothing()
    {
        await using var local = Failing();
        var (shell, prefs) = NewShell(local);
        var device = Guid.NewGuid();
        prefs.Save(new Preferences(Library: LibraryChoice.ThisComputer, Server: "saturn:5031", ThisComputerDevice: device, ThisComputerOwner: "jp"));
        var serverSession = new StoredSession("saturn:5031", "jp", Guid.NewGuid(), "b", "s");
        new SessionStore(_folder).Save(serverSession);
        var (again, _) = NewShell(local);
        await again.Start();
        Assert.True(again.UsesThisComputer);

        await again.SwitchToServer();
        Assert.False(again.UsesThisComputer);
        Assert.Equal(new Uri("http://saturn:5031/"), again.Api!.Base);
        Assert.Equal(LibraryChoice.Server, prefs.Load().Library);
        Assert.Equal(device, prefs.Load().ThisComputerDevice);
        Assert.Equal(serverSession, new SessionStore(_folder).Load());
    }

    [Fact]
    public async Task SettingsAndAccountOnThisComputer()
    {
        var api = Make.Api(admin: true);
        api.Base.Returns(ThisComputer.Base);
        api.Me(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new UserDto { Id = Guid.NewGuid(), Username = "jp", Role = UserRole.Admin, HasPassword = false }));
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>([]));
        api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SoundAnalysisStatusDto { MaxConcurrentInstances = 2, AnalysedTracks = 0, Analysing = false, CpuCores = 4, FailedTracks = 0, RemainingTracks = 0, TotalTracks = 0 }));
        api.ArtistNames(Arg.Any<CancellationToken>()).Returns(Task.FromException<ArtistNames>(
            new CoralApiException(new ApiError { Error = "no" }, System.Net.HttpStatusCode.Forbidden)));
        var (shell, _) = NewShell(null);
        shell.Api = api;
        shell.UsesThisComputer = true;

        var settings = new SettingsPageViewModel(shell);
        await settings.EnsureLoaded();
        Assert.Equal("This computer", settings.Library);
        Assert.Equal("This computer · Admin", settings.AccountLine);
        Assert.Equal(["This computer", "A Coral server"], settings.LibraryMenu().Select(m => m.Label));
        Assert.True(settings.LibraryMenu()[0].Checked);

        var account = new AccountPageViewModel(shell);
        await account.EnsureLoaded();
        Assert.False(account.HasPassword);

        Assert.Equal("Choose the folder that has your music. Coral adds new files from it.", new HomePageViewModel(shell).AddMusicLine);
        Assert.True(new MusicFoldersPageViewModel(shell).CanPickFolder);
    }

    [Fact]
    public async Task AMusicFolderThatIsGoneShowsOnHome()
    {
        var gone = Path.Combine(_folder, "unplugged");
        var api = Make.Api(admin: true);
        api.Base.Returns(ThisComputer.Base);
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>(
        [
            new MusicFolderDto { Id = Guid.NewGuid(), Path = gone, TrackCount = 3, LastScan = DateTimeOffset.UnixEpoch },
            new MusicFolderDto { Id = Guid.NewGuid(), Path = _folder, TrackCount = 3, LastScan = DateTimeOffset.UnixEpoch },
        ]));
        var (shell, _) = NewShell(null);
        shell.Api = api;
        shell.UsesThisComputer = true;

        await shell.CheckMissingFolders();
        Assert.True(shell.HasMissingFolder);
        Assert.Equal($"Can’t find the music folder {gone}.", shell.MissingFolderLine);

        var page = new MusicFoldersPageViewModel(shell);
        await page.EnsureLoaded();
        Assert.Equal(["Can’t find this folder", "3 tracks"], page.Folders.Select(f => f.Detail));
        Assert.True(page.Folders[0].Missing);

        // The folder is back: the notice goes.
        Directory.CreateDirectory(gone);
        await shell.CheckMissingFolders();
        Assert.False(shell.HasMissingFolder);
    }

    [Fact]
    public async Task TheOldTokenFileIsDeleted()
    {
        var old = Path.Combine(_folder, ShellViewModel.OldSessionFile);
        File.WriteAllText(old, """{"server":"this-computer","accessToken":"secret"}""");
        await using var local = Failing();
        NewShell(local);
        Assert.False(File.Exists(old));
    }

    [Fact]
    public async Task TheOfflineWatchLeavesALaterStartsProblemToTryAgain()
    {
        var starts = 0;
        await using var local = new ThisComputer(new ThisComputerOptions
        {
            StartEmbedded = _ =>
            {
                Interlocked.Increment(ref starts);
                throw new InvalidOperationException("broken");
            },
            FindRunning = (_, _) => Task.FromResult<Coral.Api.RunningCoral?>(null),
        });
        var (shell, prefs) = NewShell(local);
        prefs.Save(new Preferences(Library: LibraryChoice.ThisComputer, ThisComputerDevice: Guid.NewGuid(), ThisComputerOwner: "jp"));
        var (again, _) = NewShell(local);
        await again.Start();
        Assert.Equal(LocalProblem.StartFailed, again.Welcome?.Problem);
        var before = Volatile.Read(ref starts);

        // A page's request failed as unreachable: the offline watch starts, and its retry doesn't start the server.
        again.GoOffline();
        await again.RetryOfflineCommand.ExecuteAsync(null);
        Assert.Equal(before, Volatile.Read(ref starts));
        Assert.True(again.Offline);
        Assert.Equal(LocalProblem.StartFailed, again.Welcome?.Problem);

        // Try again on the cover does start again.
        await again.Welcome!.TryAgainCommand.ExecuteAsync(null);
        Assert.Equal(before + 1, Volatile.Read(ref starts));
    }
}
