using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Desktop sign-in without a password (task 409): the page asks the server in Server whether it allows local sign-in,
/// and Sign in then works with only the server address. A fake server answers status, local and login.
/// </summary>
public class SignInLocalTests
{
    /// <summary>Nothing listens here: after a sign-in, the shell's own loads fail fast.</summary>
    private const string Server = "127.0.0.1:1";

    private const string LoginBody = """
        {"accessToken":"a","refreshToken":"r","deviceId":"5b1d7f0e-8d0a-4f43-9d55-0c6c3a1b2a10","user":{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","username":"owner","role":"Admin","hasPassword":true}}
        """;

    /// <summary>The fake server: what status says, how local answers, and every path asked.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public bool Down { get; set; }
        public bool Allows { get; set; } = true;
        public bool RequiresSetup { get; set; }
        public HttpStatusCode Local { get; set; } = HttpStatusCode.OK;
        /// <summary>Per host: a status answer that waits until the test lets it go.</summary>
        public ConcurrentDictionary<string, TaskCompletionSource<bool>> Held { get; } = new();
        /// <summary>The local sign-in's answer waits for this.</summary>
        public TaskCompletionSource? LocalHeld { get; set; }
        public ConcurrentQueue<string> Asked { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Asked.Enqueue($"{request.Method} {request.RequestUri.Authority}{path}");
            if (Down) throw new HttpRequestException("Connection refused");
            switch (path)
            {
                case "/api/Auth/status":
                    var allows = Allows;
                    if (Held.TryGetValue(request.RequestUri.Authority, out var held)) allows = await held.Task.WaitAsync(ct);
                    return Json(HttpStatusCode.OK, $$"""{"requiresSetup":{{(RequiresSetup ? "true" : "false")}},"isAuthenticated":false,"localSignInAvailable":{{(allows ? "true" : "false")}},"instanceId":"test"}""");
                case "/api/Auth/local":
                    if (LocalHeld is { } wait) await wait.Task.WaitAsync(ct);
                    return Local switch
                    {
                        HttpStatusCode.OK => Json(HttpStatusCode.OK, LoginBody),
                        HttpStatusCode.Conflict => Json(Local, """{"error":"Set up Coral first"}"""),
                        _ => Json(Local, """{"error":"Local sign-in is off"}"""),
                    };
                case "/api/Auth/login":
                    return Json(HttpStatusCode.OK, LoginBody);
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        public int Count(string what) => Asked.Count(a => a.EndsWith(what, StringComparison.Ordinal));
    }

    private readonly FakeServer _server = new();
    private readonly ShellViewModel _shell;

    public SignInLocalTests()
    {
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        shell = new ShellViewModel(player, new Services.SessionStore(Path.Combine(TestTemp.Root, "coral-signin-local", Guid.NewGuid().ToString("N"))), null);
        shell.SignIn.Handler = _server;
        shell.SignIn.AskDelay = TimeSpan.Zero;
        _shell = shell;
    }

    private SignInViewModel Page => _shell.SignIn;

    /// <summary>Types the server address and waits for the page's answer.</summary>
    private async Task TypeServer(string server = Server)
    {
        Page.Server = server;
        await Page.Asking;
    }

    [Fact]
    public async Task AllowedSignsInWithOnlyTheServer()
    {
        await TypeServer();
        Assert.True(Page.IsLocalSignIn);
        Assert.Equal("Sign in available. No password needed on this network.", Page.LocalText);
        Assert.Equal("Use a username and password", Page.OtherWayLabel);
        Assert.True(Page.SubmitCommand.CanExecute(null));

        await Page.SubmitCommand.ExecuteAsync(null);

        Assert.True(_shell.IsSignedIn, Page.Message);
        Assert.Equal("owner", _shell.Username);
        Assert.Equal(1, _server.Count("/api/Auth/local"));
        Assert.Equal(0, _server.Count("/api/Auth/login"));
    }

    [Fact]
    public async Task TheOtherWayBringsTheFieldsAndTheCardBack()
    {
        await TypeServer();
        Page.OtherWayCommand.Execute(null);
        Assert.False(Page.IsLocalSignIn);
        Assert.Equal("", Page.LocalText);
        Assert.Equal("Sign in without a password", Page.OtherWayLabel);
        Assert.False(Page.SubmitCommand.CanExecute(null));

        Page.Username = "someone";
        Page.OtherWayCommand.Execute(null);
        Assert.True(Page.IsLocalSignIn);
        Assert.True(Page.SubmitCommand.CanExecute(null));
        await Page.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(1, _server.Count("/api/Auth/local"));
        Assert.Equal(0, _server.Count("/api/Auth/login"));
    }

    [Fact]
    public async Task TypingBeforeTheAnswerKeepsTheFields()
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Held[Server] = answer;
        Page.Server = Server;
        Page.Typed();
        Page.Username = "some";
        answer.SetResult(true);
        await Page.Asking;

        Assert.True(Page.LocalAvailable);
        Assert.False(Page.IsLocalSignIn);
        Assert.Equal("Sign in without a password", Page.OtherWayLabel);
    }

    [Fact]
    public async Task FieldsThatCodeFillsGiveWayToTheCard()
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Held[Server] = answer;
        Page.Server = Server;
        Page.Username = "someone";
        Page.Password = "secret";
        answer.SetResult(true);
        await Page.Asking;

        Assert.True(Page.IsLocalSignIn);
        await Page.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(1, _server.Count("/api/Auth/local"));
    }

    /// <summary>Sign in was pressed for one address, then the address changed: the old server's failure isn't about the new one.</summary>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ALateFailureOfAnOldAddressChangesNothing(HttpStatusCode late)
    {
        _server.Local = late;
        _server.LocalHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await TypeServer("127.0.0.1:2");
        var submit = Page.SubmitCommand.ExecuteAsync(null);
        await TypeServer("127.0.0.1:3");
        Assert.True(Page.IsLocalSignIn);

        _server.LocalHeld.SetResult();
        await submit;

        Assert.True(Page.IsLocalSignIn);
        Assert.False(Page.PasswordProblem);
        Assert.False(Page.ServerProblem);
        Assert.False(Page.HasMessage);
        Assert.Null(_shell.Setup);
        Assert.True(Page.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task ALateSignInKeepsTheAddressItWasSentTo()
    {
        _server.LocalHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await TypeServer();
        var submit = Page.SubmitCommand.ExecuteAsync(null);
        await TypeServer("127.0.0.1:3");
        _server.LocalHeld.SetResult();
        await submit;

        Assert.True(_shell.IsSignedIn);
        Assert.Equal(Server, _shell.Prefs.Server);
    }

    /// <summary>The server on this computer refused the app, which opens this page with its address (ThisComputerShell).</summary>
    [Fact]
    public async Task ARefusalStandsWhenTheStatusAnswersLater()
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Held[Server] = answer;
        Page.Server = Server;
        Page.RefusedLocal();
        answer.SetResult(true);
        await Page.Asking;

        Assert.False(Page.LocalAvailable);
        Assert.True(Page.PasswordProblem);
        Assert.Equal("Enter your username and password", Page.Message);
    }

    [Fact]
    public async Task AnotherAddressBringsTheFieldsBackAndDropsTheOldError()
    {
        _server.Local = HttpStatusCode.Forbidden;
        await TypeServer();
        await Page.SubmitCommand.ExecuteAsync(null);
        Assert.True(Page.PasswordProblem);

        await TypeServer("127.0.0.1:2");
        Assert.True(Page.IsLocalSignIn);
        Assert.False(Page.PasswordProblem);
        Assert.False(Page.HasMessage);

        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Held["127.0.0.1:3"] = answer;
        Page.Server = "127.0.0.1:3";
        Assert.False(Page.IsLocalSignIn);
        answer.SetResult(true);
        await Page.Asking;
        Assert.True(Page.IsLocalSignIn);
    }

    [Fact]
    public async Task AllowedWithBothFieldsUsesTheNormalLogin()
    {
        await TypeServer();
        Page.Typed();
        Page.Username = "someone";
        Page.Password = "secret";

        await Page.SubmitCommand.ExecuteAsync(null);

        Assert.True(_shell.IsSignedIn, Page.Message);
        Assert.Equal(1, _server.Count("/api/Auth/login"));
        Assert.Equal(0, _server.Count("/api/Auth/local"));
    }

    [Fact]
    public async Task AllowedWithOneFieldNeedsTheOther()
    {
        await TypeServer();
        Page.Typed();
        Page.Username = "someone";
        Assert.False(Page.SubmitCommand.CanExecute(null));
        Page.Username = "";
        Page.Password = "secret";
        Assert.False(Page.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task NotAllowedWorksAsBefore()
    {
        _server.Allows = false;
        await TypeServer();
        Assert.False(Page.LocalAvailable);
        Assert.False(Page.SubmitCommand.CanExecute(null));

        Page.Typed();
        Page.Username = "someone";
        Page.Password = "secret";
        Assert.True(Page.SubmitCommand.CanExecute(null));
        await Page.SubmitCommand.ExecuteAsync(null);
        Assert.True(_shell.IsSignedIn, Page.Message);
        Assert.Equal(0, _server.Count("/api/Auth/local"));
    }

    [Fact]
    public async Task RefusedAsksForUsernameAndPassword()
    {
        _server.Local = HttpStatusCode.Forbidden;
        await TypeServer();
        Assert.True(Page.SubmitCommand.CanExecute(null));

        await Page.SubmitCommand.ExecuteAsync(null);

        Assert.False(_shell.IsSignedIn);
        Assert.False(Page.LocalAvailable);
        Assert.True(Page.PasswordProblem);
        Assert.False(Page.ServerProblem);
        Assert.Equal("Enter your username and password", Page.Message);
        Assert.True(Page.HasMessage);
        Assert.False(Page.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task UnreachableServerWorksAsBefore()
    {
        _server.Down = true;
        await TypeServer();
        Assert.False(Page.LocalAvailable);
        Assert.False(Page.ServerProblem);
        Assert.Null(Page.Message);
        Assert.False(Page.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task ServerNotSetUpOffersSetup()
    {
        _server.RequiresSetup = true;
        await TypeServer();
        Assert.False(Page.LocalAvailable);
        Assert.True(Page.ServerNeedsSetup);
        Assert.Equal("Set up", Page.SubmitLabel);
        Assert.Equal("This server isn’t set up yet.", Page.Note);
        Assert.True(Page.SubmitCommand.CanExecute(null));

        Page.Username = "someone";
        await Page.SubmitCommand.ExecuteAsync(null);
        Assert.Equal("someone", _shell.Setup?.Username);
        Assert.False(_shell.ShowsSignIn);
        Assert.Equal(0, _server.Count("/api/Auth/login"));
    }

    [Fact]
    public async Task ALocalSignInBeforeSetupOpensSetup()
    {
        // The status said yes, then the server was reset before Sign in.
        _server.Local = HttpStatusCode.Conflict;
        await TypeServer();

        await Page.SubmitCommand.ExecuteAsync(null);

        Assert.False(_shell.IsSignedIn);
        Assert.NotNull(_shell.Setup);
        Assert.Equal(SetupStep.Account, _shell.Setup.Step);
        Assert.False(Page.HasMessage);
    }

    [Fact]
    public async Task AnOldAnswerForAChangedAddressIsDropped()
    {
        var first = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _server.Held["127.0.0.1:2"] = first;
        Page.Server = "127.0.0.1:2";
        var old = Page.Asking;
        await WaitFor(() => _server.Count("127.0.0.1:2/api/Auth/status") == 1);

        _server.Allows = false;
        await TypeServer("127.0.0.1:3");
        Assert.False(Page.LocalAvailable);

        // The first server answers yes after the address changed.
        first.SetResult(true);
        await old;
        Assert.False(Page.LocalAvailable);
        Assert.False(Page.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task TypingAsksOnceItPauses()
    {
        Page.AskDelay = TimeSpan.FromMilliseconds(300);
        foreach (var s in new[] { "1", "12", "127", "127.0.0.1", "127.0.0.1:1" }) Page.Server = s;
        Assert.False(Page.LocalAvailable);
        await Page.Asking;

        Assert.True(Page.LocalAvailable);
        Assert.Equal(["GET 127.0.0.1:1/api/Auth/status"], _server.Asked.ToArray());
    }

    [Fact]
    public async Task AfterSignOutItStaysSignedOut()
    {
        await TypeServer();
        // Signed in with a password: the username is still there after Sign out.
        Page.Typed();
        Page.Username = "someone";
        Page.Password = "secret";
        await Page.SubmitCommand.ExecuteAsync(null);
        Assert.True(_shell.IsSignedIn, Page.Message);

        _shell.SignOut();
        await Page.Asking;

        Assert.False(_shell.IsSignedIn);
        Assert.Equal(Server, Page.Server);
        // The card shows, and the page waits for the user to press Sign in.
        Assert.True(Page.IsLocalSignIn);
        Assert.True(Page.SubmitCommand.CanExecute(null));
        Assert.Equal(0, _server.Count("/api/Auth/local"));
    }

    [Fact]
    public async Task ASavedSessionDoesNotAsk()
    {
        Page.AskDelay = TimeSpan.FromMilliseconds(50);
        await TypeServer();
        await Page.SubmitCommand.ExecuteAsync(null);
        var asked = _server.Count("/api/Auth/status");

        // A new launch opens the saved session at once.
        Page.Server = Server + "/";
        await Page.Asking;
        Assert.Equal(asked, _server.Count("/api/Auth/status"));
    }

    /// <summary>Against the kiruna coral server (skips without KIRUNA_SERVICE_CORAL_URL): a real local sign-in.</summary>
    [Fact]
    public async Task RealServerSignsInWithoutAPassword()
    {
        if (RealServer.Url is not { } url) return;
        Page.Handler = null;
        await TypeServer(url.ToString());
        Assert.True(Page.LocalAvailable);

        await Page.SubmitCommand.ExecuteAsync(null);

        Assert.True(_shell.IsSignedIn, Page.Message);
        Assert.False(string.IsNullOrEmpty(_shell.Username));
        _shell.SignOut();
    }

    private static async Task WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
