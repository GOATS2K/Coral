using System.Diagnostics;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// A saved server that doesn't answer any more (task 473): the start doesn't wait for it, Sign out and switching to
/// This computer send nothing to it, and the library choice is saved before anything else. prefs.json's Library alone
/// decides where the music comes from; session.json only keeps the server's tokens.
/// </summary>
public class ServerGoneTests
{
    private readonly string _folder = TestTemp.Dir("server-gone").FullName;
    private readonly GoneServer _gone = new();

    private const string Server = "127.0.0.1:5000";
    private static readonly StoredSession Session = new(Server, "jp", Guid.NewGuid(), "access", "refresh");

    /// <summary>A server that never answers: every request fails as a refused connection, and is counted.</summary>
    private sealed class GoneServer : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Enqueue(request.RequestUri!.AbsolutePath);
            throw new HttpRequestException("Connection refused");
        }

        public List<string> Logouts() => Asked.Where(p => p.Contains("logout", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>A ThisComputer whose built-in server waits for <paramref name="gate"/>, then fails to start.</summary>
    private static ThisComputer Local(TaskCompletionSource? gate = null) => new(new ThisComputerOptions
    {
        StartEmbedded = async _ =>
        {
            if (gate is not null) await gate.Task;
            throw new InvalidOperationException("no built-in server in this test");
        },
        FindRunning = (_, _) => Task.FromResult<Coral.Api.RunningCoral?>(null),
    });

    private (ShellViewModel Shell, PreferencesStore Prefs, SessionStore Sessions) NewShell(ThisComputer? local)
    {
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        var prefs = new PreferencesStore(_folder);
        var sessions = new SessionStore(_folder);
        shell = new ShellViewModel(player, sessions, null, prefs, thisComputer: local) { ApiHandler = _gone };
        return (shell, prefs, sessions);
    }

    private void Saved(Preferences prefs, StoredSession? session)
    {
        new PreferencesStore(_folder).Save(prefs);
        new SessionStore(_folder).Save(session);
    }

    [Fact]
    public async Task AStartWithAServerThatIsGoneOpensHomeAtOnce()
    {
        Saved(new Preferences(Server: Server, Library: LibraryChoice.Server), Session);
        await using var local = Local();
        var (shell, _, _) = NewShell(local);
        var clock = Stopwatch.StartNew();
        await shell.Start();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"the start took {clock.Elapsed}");
        Assert.True(shell.IsSignedIn);
        Assert.False(shell.ShowsWelcome);
        Assert.Equal(new Uri($"http://{Server}/"), shell.Api!.Base);
        Assert.IsType<HomePageViewModel>(shell.CurrentPage);
    }

    [Fact]
    public async Task AStartForThisComputerKeepsTheServersSession()
    {
        // The two files disagree: prefs.json says This computer, session.json still holds the server.
        Saved(new Preferences(Server: Server, Library: LibraryChoice.ThisComputer, ThisComputerDevice: Guid.NewGuid(), ThisComputerOwner: "jp"), Session);
        await using var local = Local();
        var (shell, _, sessions) = NewShell(local);
        await shell.Start();
        Assert.True(shell.UsesThisComputer);
        Assert.Equal(ThisComputer.Base, shell.Api!.Base);
        Assert.Empty(_gone.Asked);
        Assert.Equal(Session, sessions.Load());
    }

    [Fact]
    public async Task AStartForThisComputerWithNoDeviceYetUsesThisComputer()
    {
        Saved(new Preferences(Server: Server, Library: LibraryChoice.ThisComputer), Session);
        await using var local = Local();
        var (shell, _, _) = NewShell(local);
        await shell.Start();
        // "Use this computer" ran: its problem shows on the first start's page, and the server isn't opened.
        Assert.True(shell.ShowsWelcome);
        Assert.Equal(LocalProblem.StartFailed, shell.Welcome!.Problem);
        Assert.Null(shell.Api);
        Assert.Empty(_gone.Asked);
    }

    [Fact]
    public async Task AStartForAServerWithNoSessionShowsSignIn()
    {
        Saved(new Preferences(Server: Server, Library: LibraryChoice.Server), null);
        await using var local = Local();
        var (shell, _, _) = NewShell(local);
        await shell.Start();
        Assert.True(shell.ShowsSignIn);
        Assert.Equal(Server, shell.SignIn.Server);
    }

    [Fact]
    public async Task AStartWithNoChoiceFromAnOlderBuildOpensItsServer()
    {
        Saved(new Preferences(Server: Server), Session);
        await using var local = Local();
        var (shell, _, _) = NewShell(local);
        await shell.Start();
        Assert.False(shell.UsesThisComputer);
        Assert.Equal(new Uri($"http://{Server}/"), shell.Api!.Base);
    }

    [Fact]
    public async Task SwitchingToThisComputerSavesTheChoiceFirstAndSendsNothing()
    {
        Saved(new Preferences(Server: Server, Library: LibraryChoice.Server), Session);
        var gate = new TaskCompletionSource();
        await using var local = Local(gate);
        var (shell, prefs, sessions) = NewShell(local);
        await shell.Start();
        shell.GoOffline();

        var clock = Stopwatch.StartNew();
        var switching = shell.SwitchToThisComputer();
        // The built-in server is still starting: Coral closing now opens This computer next time.
        Assert.False(switching.IsCompleted);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"the switch waited {clock.Elapsed}");
        Assert.Equal(LibraryChoice.ThisComputer, prefs.Load().Library);
        Assert.Equal(Session, sessions.Load());
        Assert.True(shell.ShowsWelcome);
        Assert.True(shell.Welcome!.Starting);

        // The next start (its own built-in server, as a new process would have).
        await using var nextLocal = Local();
        var (next, _, _) = NewShell(nextLocal);
        await next.Start();
        Assert.Null(next.Api);
        Assert.True(next.ShowsWelcome);

        gate.SetResult();
        await switching;
        Assert.Empty(_gone.Logouts());
        Assert.Equal(Session, sessions.Load());
    }

    [Fact]
    public async Task SignOutWhileTheServerIsGoneSendsNothing()
    {
        Saved(new Preferences(Server: Server, Library: LibraryChoice.Server), Session);
        await using var local = Local();
        var (shell, _, sessions) = NewShell(local);
        await shell.Start();
        shell.GoOffline();

        var clock = Stopwatch.StartNew();
        await shell.SignOutHereCommand.ExecuteAsync(null);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"Sign out waited {clock.Elapsed}");
        Assert.True(shell.ShowsSignIn);
        Assert.Null(sessions.Load());
        Assert.Empty(_gone.Logouts());
    }
}
