using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Setup in the app (task 414): the sign-in page offers it, step 1 creates the admin account, step 2 adds folders.
/// A fake server answers status, register, music folders and system info; the shell's own API uses it too.
/// </summary>
public class SetupTests
{
    /// <summary>Nothing listens here (the hub fails fast); HTTP goes to the fake server.</summary>
    private const string Local = "127.0.0.1:1";
    /// <summary>A server on another computer: the name doesn't resolve, so it isn't this one.</summary>
    private const string Remote = "coral-remote.invalid:1";

    private const string LoginBody = """
        {"accessToken":"a","refreshToken":"r","deviceId":"5b1d7f0e-8d0a-4f43-9d55-0c6c3a1b2a10","user":{"id":"0f8fad5b-d9cb-469f-a165-70867728950e","username":"owner","role":"Admin","hasPassword":true}}
        """;

    private sealed class FakeServer : HttpMessageHandler
    {
        public bool Down { get; set; }
        public bool HasUser { get; set; }
        public string? Os { get; set; } = "Linux";
        public List<MusicFolderDto> Folders { get; } = [];
        public ConcurrentQueue<string> Asked { get; } = new();
        /// <summary>A server before the waiting scans: no scanHeld, and a scan listed only once it is counted.</summary>
        public bool OlderServer { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Asked.Enqueue($"{request.Method} {path}");
            if (Down) throw new HttpRequestException("Connection refused");
            switch (request.Method.Method, path)
            {
                case ("GET", "/api/Auth/status"):
                    return Json(HttpStatusCode.OK, $$"""{"requiresSetup":{{(HasUser ? "false" : "true")}},"isAuthenticated":false,"localSignInAvailable":false,"instanceId":"test"}""");
                case ("POST", "/api/Auth/register"):
                    if (HasUser) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                    var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
                    if (body.GetProperty("username").GetString()!.Contains(' '))
                        return Json(HttpStatusCode.BadRequest, """{"error":"Username must contain only letters, numbers, dashes, and underscores"}""");
                    HasUser = true;
                    return Json(HttpStatusCode.OK, LoginBody);
                case ("GET", "/api/Onboarding/system-info"):
                    return Os is null
                        ? Json(HttpStatusCode.InternalServerError, """{"error":"broken"}""")
                        : Json(HttpStatusCode.OK, $$"""{"cpuCores":4,"maxConcurrentInstances":2,"os":"{{Os}}"}""");
                case ("GET", "/api/music-folders"):
                    return Json(HttpStatusCode.OK, JsonSerializer.Serialize(Folders));
                case ("POST", "/api/music-folders"):
                    var folder = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.GetProperty("path").GetString()!;
                    if (folder.Contains("missing")) return Json(HttpStatusCode.BadRequest, """{"error":"That folder doesn't exist on the server."}""");
                    var dto = new MusicFolderDto
                    {
                        Id = Guid.NewGuid(), Path = folder, TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch, Scan = Scanning(folder, 3), ScanHeld = OlderServer ? null : false,
                        GpuOffer = folder.Contains("big") ? new GpuOfferDto { DownloadBytes = 1_800_000_000 } : null,
                    };
                    Folders.Add(dto with { GpuOffer = null, Scan = OlderServer ? null : dto.Scan });
                    return Json(HttpStatusCode.Created, JsonSerializer.Serialize(dto));
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        public static ScanJobProgress Scanning(string name, int done) => new()
        {
            RequestId = Guid.NewGuid(), LibraryId = Guid.NewGuid(), LibraryName = name, ExpectedTracks = 10, TracksAdded = done,
            TracksUpdated = 0, TracksDeleted = 0, TracksSkipped = 0, EmbeddingsCompleted = 0, StartedAt = DateTimeOffset.UnixEpoch, IsFailed = false,
        };

        /// <summary>Every scan finishes with 10 tracks.</summary>
        public void FinishScans()
        {
            for (var i = 0; i < Folders.Count; i++) Folders[i] = Folders[i] with { Scan = null, TrackCount = 10 };
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        public int Count(string what) => Asked.Count(a => a.EndsWith(what, StringComparison.Ordinal));
    }

    private readonly FakeServer _server = new();
    private readonly string _sessions = Path.Combine(TestTemp.Root, "coral-setup", Guid.NewGuid().ToString("N"));
    private readonly ShellViewModel _shell;

    public SetupTests() => _shell = NewShell();

    private ShellViewModel NewShell()
    {
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        shell = new ShellViewModel(player, new Services.SessionStore(_sessions), null) { ApiHandler = _server };
        shell.SignIn.Handler = _server;
        shell.SignIn.AskDelay = TimeSpan.Zero;
        return shell;
    }

    private SignInViewModel Page => _shell.SignIn;

    /// <summary>The sign-in page finds the server isn't set up; Set up opens step 1.</summary>
    private async Task<SetupViewModel> OpenSetup(string server = Local, string username = "owner", string password = "secret")
    {
        Page.Server = server;
        await Page.Asking;
        Page.Username = username;
        Page.Password = password;
        await Page.SubmitCommand.ExecuteAsync(null);
        var setup = Assert.IsType<SetupViewModel>(_shell.Setup);
        setup.RetryEvery = TimeSpan.FromHours(1);
        setup.WatchEvery = TimeSpan.FromMilliseconds(20);
        return setup;
    }

    private async Task<SetupViewModel> AtStep2(string server = Local)
    {
        var setup = await OpenSetup(server);
        await setup.ContinueCommand.ExecuteAsync(null);
        Assert.Equal(SetupStep.Music, setup.Step);
        return setup;
    }

    [Fact]
    public async Task SetUpOpensStep1WithWhatWasTyped()
    {
        var setup = await OpenSetup(username: "me", password: "pw");
        Assert.Equal(SetupStep.Account, setup.Step);
        Assert.Equal("Create the admin account", setup.Title);
        Assert.Equal("me", setup.Username);
        Assert.Equal("pw", setup.Password);
        Assert.Equal(Local, setup.ServerAddress);
        Assert.Equal("", Page.Password);
        Assert.False(_shell.ShowsSignIn);
        Assert.True(_shell.IsSettingUp);
    }

    [Fact]
    public async Task Step1SignsInAndSavesTheSession()
    {
        var setup = await AtStep2();
        Assert.True(_shell.IsSignedIn);
        Assert.Equal("owner", _shell.Username);
        Assert.Same(setup, _shell.Setup);
        Assert.Equal("", setup.Password);
        Assert.Equal("Add your music", setup.Title);
        Assert.Equal(1, _server.Count("/api/Auth/register"));

        // The app closes here: the next start opens Home, signed in, with no setup.
        var next = NewShell();
        await next.Start();
        Assert.True(next.IsSignedIn);
        Assert.Null(next.Setup);
        Assert.IsType<HomePageViewModel>(next.CurrentPage);
    }

    [Fact]
    public async Task ARefusedNameRingsUsername()
    {
        var setup = await OpenSetup(username: "my name");
        await setup.ContinueCommand.ExecuteAsync(null);
        Assert.False(_shell.IsSignedIn);
        Assert.Equal(SetupStep.Account, setup.Step);
        Assert.True(setup.UsernameProblem);
        Assert.Equal("Username must contain only letters, numbers, dashes, and underscores", setup.Message);

        setup.Username = "my-name";
        Assert.False(setup.UsernameProblem);
    }

    [Fact]
    public async Task SetUpByOthersGoesBackToSignIn()
    {
        var setup = await OpenSetup(username: "me");
        _server.HasUser = true;
        await setup.ContinueCommand.ExecuteAsync(null);
        Assert.Null(_shell.Setup);
        Assert.False(_shell.IsSignedIn);
        Assert.True(_shell.ShowsSignIn);
        Assert.Equal("me", Page.Username);
        Assert.Equal("", Page.Password);
        Assert.Equal("This server is set up. Sign in.", Page.Note);
        await Page.Asking;
        Assert.False(Page.ServerNeedsSetup);
        Assert.Equal("Sign in", Page.SubmitLabel);
        Assert.Equal("This server is set up. Sign in.", Page.Note);
    }

    [Fact]
    public async Task Step1ServerGoneKeepsTheUsername()
    {
        var setup = await OpenSetup(username: "me");
        _server.Down = true;
        await setup.ContinueCommand.ExecuteAsync(null);
        Assert.True(setup.Down);
        Assert.False(setup.IsAccountForm);
        Assert.Equal("me", setup.Username);
        Assert.Equal("", setup.Password);

        // Try again while it's still down: still down.
        await setup.TryAgainCommand.ExecuteAsync(null);
        Assert.True(setup.Down);

        _server.Down = false;
        await setup.TryAgainCommand.ExecuteAsync(null);
        Assert.False(setup.Down);
        Assert.True(setup.IsAccountForm);
        Assert.Equal("me", setup.Username);
    }

    [Fact]
    public async Task Step1ServerBackAndSetUpByOthersGoesToSignIn()
    {
        var setup = await OpenSetup(username: "me");
        _server.Down = true;
        await setup.ContinueCommand.ExecuteAsync(null);
        _server.Down = false;
        _server.HasUser = true;
        await setup.TryAgainCommand.ExecuteAsync(null);
        Assert.Null(_shell.Setup);
        Assert.Equal("This server is set up. Sign in.", Page.Note);
        Assert.Equal("me", Page.Username);
    }

    [Fact]
    public async Task TryAgainRunsByItselfWhileDown()
    {
        var setup = await OpenSetup();
        setup.RetryEvery = TimeSpan.FromMilliseconds(20);
        _server.Down = true;
        await setup.ContinueCommand.ExecuteAsync(null);
        Assert.True(setup.Down);
        _server.Down = false;
        await setup.Retrying.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(setup.Down);
    }

    [Fact]
    public async Task ChangeServerGoesBack()
    {
        var setup = await OpenSetup(username: "me");
        setup.ChangeServerCommand.Execute(null);
        Assert.Null(_shell.Setup);
        Assert.True(_shell.ShowsSignIn);
        Assert.Equal("me", Page.Username);
        await Page.Asking;
        Assert.True(Page.ServerNeedsSetup);
        Assert.Equal("This server isn’t set up yet.", Page.Note);
    }

    [Fact]
    public async Task OnThisComputerTheFolderPickerAdds()
    {
        var setup = await AtStep2(Local);
        Assert.True(setup.CanPickFolder);
        Assert.Equal("~/Music", setup.FolderPlaceholder);

        await setup.AddPicked("/home/me/Music");
        Assert.Equal(["/home/me/Music"], setup.Folders.Select(f => f.Path));
        Assert.Equal("Scanning · 3 of 10", setup.Folders[0].Detail);
    }

    [Theory]
    [InlineData("Windows", @"C:\Music")]
    [InlineData("MacOS", "/Users/you/Music")]
    [InlineData("Linux", "/srv/music")]
    [InlineData(null, "/path/to/music")]
    public async Task OnAnotherComputerThePlaceholderFollowsItsOs(string? os, string placeholder)
    {
        _server.Os = os;
        var setup = await AtStep2(Remote);
        Assert.False(setup.CanPickFolder);
        Assert.Equal(placeholder, setup.FolderPlaceholder);
        Assert.False(setup.Down);
    }

    /// <summary>The example works when it is typed: the server doesn't know "~".</summary>
    [Fact]
    public async Task OnThisComputerTildeIsTheHomeFolder()
    {
        var setup = await AtStep2(Local);
        setup.NewPath = " ~/Music ";
        await setup.AddCommand.ExecuteAsync(null);
        Assert.Equal(Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "/Music"), Assert.Single(setup.Folders).Path);
        Assert.Equal("", setup.NewPath);
    }

    /// <summary>Settings › Music folders uses the same: elsewhere "~" goes to the server as it is typed.</summary>
    [Fact]
    public void TildeMeansNothingOnAnotherComputer()
    {
        Assert.Equal("~/Music", MusicFoldersPageViewModel.TypedPath(" ~/Music ", here: false));
        Assert.Equal("/srv/~x", MusicFoldersPageViewModel.TypedPath("/srv/~x", here: true));
        Assert.Equal("~other/Music", MusicFoldersPageViewModel.TypedPath("~other/Music", here: true));
    }

    [Fact]
    public async Task AddShowsTheScanUntilItEnds()
    {
        var setup = await AtStep2(Remote);
        setup.NewPath = " /srv/music ";
        await setup.AddCommand.ExecuteAsync(null);
        Assert.Equal("", setup.NewPath);
        Assert.Equal("Scanning · 3 of 10", Assert.Single(setup.Folders).Detail);

        _server.FinishScans();
        await setup.Watching.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("10 tracks", Assert.Single(setup.Folders).Detail);
    }

    [Fact]
    public async Task AnOlderServersScan_ShowsOnceCounted_WithoutOpeningTheStepAgain()
    {
        _server.OlderServer = true;
        var setup = await AtStep2(Remote);
        setup.NewPath = "/srv/music";
        await setup.AddCommand.ExecuteAsync(null);
        // Its files aren't counted yet: an older server lists no scan, and no hub tells this step of it
        Assert.Equal("0 tracks", Assert.Single(setup.Folders).Detail);

        _server.Folders[0] = _server.Folders[0] with { Scan = FakeServer.Scanning("/srv/music", 3) };
        await Until(() => setup.Folders[0].Detail == "Scanning · 3 of 10");
        _server.FinishScans();
        await Until(() => setup.Folders[0].Detail == "10 tracks");
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }

    [Fact]
    public async Task AServerErrorShowsItsLine()
    {
        var setup = await AtStep2(Remote);
        setup.NewPath = "/srv/missing";
        await setup.AddCommand.ExecuteAsync(null);
        Assert.Equal("That folder doesn't exist on the server.", setup.Message);
        Assert.Equal("/srv/missing", setup.NewPath);
        Assert.Empty(setup.Folders);
        Assert.False(setup.Down);
    }

    [Fact]
    public async Task ALargeFolderOpensTheGpuOffer()
    {
        var setup = await AtStep2(Remote);
        // The held-scan check after sign-in can't open its own offer here (no GPU status on the fake).
        setup.NewPath = "/srv/big";
        await setup.AddCommand.ExecuteAsync(null);
        var offer = Assert.IsType<GpuOfferDialog>(_shell.Modal);
        Assert.Contains("1.8 GB", offer.Body);
        Assert.Same(setup, _shell.Setup);
        offer.Stop();
    }

    [Fact]
    public async Task Step2ServerGoneKeepsThePath()
    {
        var setup = await AtStep2(Remote);
        _server.Down = true;
        setup.NewPath = "/srv/music/flac";
        await setup.AddCommand.ExecuteAsync(null);
        Assert.True(setup.Down);
        Assert.False(setup.IsMusicForm);
        Assert.Equal("/srv/music/flac", setup.NewPath);

        _server.Down = false;
        await setup.TryAgainCommand.ExecuteAsync(null);
        Assert.False(setup.Down);
        Assert.True(setup.IsMusicForm);
        Assert.Equal("/srv/music/flac", setup.NewPath);
    }

    [Fact]
    public async Task DoneOpensHome()
    {
        var setup = await AtStep2(Remote);
        setup.DoneCommand.Execute(null);
        Assert.Null(_shell.Setup);
        Assert.True(_shell.IsSignedIn);
        Assert.False(_shell.ShowsSignIn);
        Assert.IsType<HomePageViewModel>(_shell.CurrentPage);
    }

    [Fact]
    public async Task SignOutEndsSetup()
    {
        await AtStep2(Remote);
        _shell.SignOut();
        Assert.Null(_shell.Setup);
        Assert.True(_shell.ShowsSignIn);
    }
}
