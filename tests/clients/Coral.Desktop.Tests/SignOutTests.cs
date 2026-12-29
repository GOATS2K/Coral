using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Coral.Desktop.Tests;

/// <summary>
/// Sign out with a server that is slow, silent or answers an error: the sign-in page shows after 2 s at the latest, and
/// the old session's late answers change nothing. The clock is a fake one, so no test waits 2 s.
/// </summary>
[Collection(nameof(Snapshots))]
public class SignOutTests
{
    private const string Server = "127.0.0.1:1";
    private static readonly StoredSession Session = new(Server, "jp", Guid.NewGuid(), "access", "refresh");
    private static readonly StoredSession Next = new(Server, "jp", Guid.NewGuid(), "access-2", "refresh-2");

    /// <summary>A server that answers logout and refresh when the test says so, and everything else with 404.</summary>
    private sealed class SlowServer : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = [];
        public TaskCompletionSource<HttpResponseMessage> Logout { get; } = new();
        public TaskCompletionSource<HttpResponseMessage> Refresh { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Asked.Enqueue(path);
            return path switch
            {
                "/api/Auth/logout" => Logout.Task,
                "/api/Auth/refresh" => Refresh.Task,
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            };
        }

        public int Count(string path) => Asked.Count(p => p == path);
    }

    private readonly SlowServer _server = new();
    private readonly FakeTimeProvider _time = new();
    private readonly SessionStore _sessions = new(TestTemp.Dir("sign-out").FullName);

    private async Task<ShellViewModel> SignedIn()
    {
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api, _time) { Autoplay = false };
        _sessions.Save(Session);
        shell = new ShellViewModel(player, _sessions, null) { ApiHandler = _server };
        shell.SignIn.Handler = _server;
        await shell.Start();
        Assert.True(shell.IsSignedIn);
        return shell;
    }

    private static LoginResponse Login(StoredSession s) => new()
    {
        AccessToken = s.AccessToken, RefreshToken = s.RefreshToken, DeviceId = s.DeviceId,
        User = new UserDto { Id = Guid.NewGuid(), Username = s.Username, Role = UserRole.Admin, HasPassword = true },
    };

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Assert.True(done());
    }

    [AvaloniaFact]
    public async Task ASilentServerHoldsSignOutForTwoSeconds()
    {
        var shell = await SignedIn();
        var signingOut = shell.SignOutHereCommand.ExecuteAsync(null);
        await Until(() => _server.Count("/api/Auth/logout") == 1);
        // Coral closed now: the next start shows the sign-in page.
        Assert.Null(_sessions.Load());
        // A second click has nothing to run.
        Assert.False(shell.SignOutHereCommand.CanExecute(null));

        _time.Advance(TimeSpan.FromMilliseconds(1900));
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.IsSignedIn);

        _time.Advance(TimeSpan.FromMilliseconds(100));
        await signingOut;
        Assert.True(shell.ShowsSignIn);
        Assert.Null(_sessions.Load());
        Assert.Equal(1, _server.Count("/api/Auth/logout"));
    }

    [AvaloniaTheory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AnAnswerEndsTheWaitAtOnce(HttpStatusCode status)
    {
        var shell = await SignedIn();
        _server.Logout.SetResult(new HttpResponseMessage(status));
        // The clock stands still: no part of the 2 s has passed.
        await shell.SignOutHereCommand.ExecuteAsync(null);
        Assert.True(shell.ShowsSignIn);
        Assert.Null(_sessions.Load());
    }

    [AvaloniaFact]
    public async Task ALateRefusalLeavesTheNextSignInAlone()
    {
        var shell = await SignedIn();
        var signingOut = shell.SignOutHereCommand.ExecuteAsync(null);
        await Until(() => _server.Count("/api/Auth/logout") == 1);
        _time.Advance(ShellViewModel.SignOutWait);
        await signingOut;

        await shell.SignedIn(new Uri($"http://{Server}/"), Server, Login(Next));
        var api = shell.Api;
        // The old session's logout ends now: its token has run out, and the server refuses to refresh it.
        _server.Logout.SetResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await Until(() => _server.Count("/api/Auth/refresh") == 1);
        _server.Refresh.SetResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await Settle();

        Assert.Same(api, shell.Api);
        Assert.Equal(Next, _sessions.Load());
    }

    [AvaloniaFact]
    public async Task ALateTokenIsNotSaved()
    {
        var shell = await SignedIn();
        var signingOut = shell.SignOutHereCommand.ExecuteAsync(null);
        await Until(() => _server.Count("/api/Auth/logout") == 1);
        _time.Advance(ShellViewModel.SignOutWait);
        await signingOut;

        _server.Logout.SetResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await Until(() => _server.Count("/api/Auth/refresh") == 1);
        _server.Refresh.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"accessToken":"late","refreshToken":"refresh"}""", Encoding.UTF8, "application/json"),
        });
        // The logout goes out again with the new token: the session on the server still ends.
        await Until(() => _server.Count("/api/Auth/logout") == 2);

        Assert.Null(_sessions.Load());
        Assert.True(shell.ShowsSignIn);
    }

    /// <summary>Lets the answers that are ready run to their end.</summary>
    private static async Task Settle()
    {
        for (var i = 0; i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(5);
        }
    }
}
