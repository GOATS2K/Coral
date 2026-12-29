using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Setup in the app (task 414): the sign-in page offers it, step 1 creates the admin account, step 2 adds folders.
/// A fake server answers status, register, music folders and system info; the shell's own API uses it too.
/// </summary>
[Collection(nameof(Snapshots))]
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
        /// <summary>Done's answer is lost: the folders are added, or not.</summary>
        public bool? LostAndAdded { get; set; }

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
                case ("GET", "/api/Onboarding/root-directories"):
                    return Json(HttpStatusCode.OK, """["/"]""");
                case ("GET", "/api/Onboarding/list-directories"):
                    return Json(HttpStatusCode.OK, """["/srv/music"]""");
                case ("GET", "/api/music-folders/count"):
                    return Json(HttpStatusCode.OK, """{"path":"x","found":10,"done":true}""");
                case ("POST", "/api/music-folders/batch"):
                    var asked = JsonSerializer.Deserialize<AddMusicFoldersRequest>(await request.Content!.ReadAsStringAsync(ct))!.Folders;
                    if (asked.FirstOrDefault(f => f.Path.Contains("missing")) is { } gone)
                        return Json(HttpStatusCode.BadRequest, JsonSerializer.Serialize(new FolderProblemListApiError
                        {
                            Error = "No folder was added.",
                            Data = [new FolderProblem { Path = gone.Path, Reason = FolderProblemReason.NotFound, Message = "That folder doesn't exist on the server." }],
                        }));
                    var folders = asked.Select(f => new MusicFolderDto
                    {
                        Id = Guid.NewGuid(), Path = f.Path, TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch, Scan = Scanning(f.Path, 3), ScanHeld = false,
                    }).ToList();
                    if (LostAndAdded != false) Folders.AddRange(folders);
                    if (LostAndAdded is not null)
                    {
                        Down = true;
                        throw new HttpRequestException("Connection reset");
                    }
                    return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new MusicFoldersAddedDto
                    {
                        Folders = folders, GpuOffer = asked.Any(f => f.Path.Contains("big")) ? new GpuOfferDto { DownloadBytes = 1_800_000_000 } : null,
                    }));
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        public static ScanJobProgress Scanning(string name, int done) => new()
        {
            RequestId = Guid.NewGuid(), LibraryId = Guid.NewGuid(), LibraryName = name, ExpectedTracks = 10, TracksAdded = done,
            TracksUpdated = 0, TracksDeleted = 0, TracksSkipped = 0, EmbeddingsCompleted = 0, StartedAt = DateTimeOffset.UnixEpoch, IsFailed = false,
        };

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

    /// <summary>Types a path and presses Enter.</summary>
    private static AddMusicWizard Pick(SetupViewModel setup, string path)
    {
        var music = Assert.IsType<AddMusicWizard>(setup.Music);
        music.Path = path;
        music.Enter();
        return music;
    }

    /// <summary>A server that runs on this computer, such as Docker, has its own folders too: its list, no picker.</summary>
    [AvaloniaTheory]
    [InlineData(Local)]
    [InlineData(Remote)]
    public async Task EveryServerListsItsOwnFolders(string server)
    {
        var setup = await AtStep2(server);
        var music = setup.Music!;
        Assert.False(music.UsesPicker);
        await Gpus.Pump(() => music.Directories.Count > 0);
        Assert.Equal("/", Assert.Single(music.Directories).Path);
        // "~" goes to the server as it is typed.
        Assert.Equal("~/Music", Assert.Single(Pick(setup, " ~/Music ").Picked).Path);
    }

    [AvaloniaFact]
    public async Task DoneAddsAndOpensHome()
    {
        var setup = await AtStep2(Remote);
        var music = Pick(setup, " /srv/music ");
        Assert.Equal("", music.Path);
        Assert.Empty(_server.Folders);
        await music.DoneCommand.ExecuteAsync(null);
        Assert.Equal("/srv/music", Assert.Single(_server.Folders).Path);
        Assert.Null(_shell.Setup);
        Assert.IsType<HomePageViewModel>(_shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task AProblemShowsAtItsFolder()
    {
        var setup = await AtStep2(Remote);
        Pick(setup, "/srv/music");
        var music = Pick(setup, "/srv/missing");
        await music.DoneCommand.ExecuteAsync(null);
        Assert.Equal([null, "That folder doesn't exist on the server."], music.Picked.Select(f => f.Error));
        Assert.Null(music.Message);
        Assert.Same(setup, _shell.Setup);
        Assert.False(setup.Down);
    }

    [AvaloniaFact]
    public async Task ALargeFolderOpensTheGpuOfferOverHome()
    {
        var setup = await AtStep2(Remote);
        await Pick(setup, "/srv/big").DoneCommand.ExecuteAsync(null);
        var offer = Assert.IsType<GpuOfferDialog>(_shell.Modal);
        Assert.Contains("1.8 GB", offer.Body);
        Assert.Null(_shell.Setup);
        offer.Stop();
    }

    [AvaloniaFact]
    public async Task Step2ServerGoneKeepsTheFoldersAndThePath()
    {
        var setup = await AtStep2(Remote);
        var music = Pick(setup, "/srv/music");
        await Gpus.Pump(() => music.Picked[0].Counted);
        _server.Down = true;
        music.Path = "/srv/music/flac";
        await Gpus.Pump(() => setup.Down); // the folder list asks
        Assert.False(setup.IsMusicForm);

        _server.Down = false;
        await setup.TryAgainCommand.ExecuteAsync(null);
        Assert.False(setup.Down);
        Assert.True(setup.IsMusicForm);
        Assert.Equal("/srv/music/flac", music.Path);
        Assert.Equal("/srv/music", Assert.Single(music.Picked).Path);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DoneWithNoAnswerLooksAgainWhenTheServerIsBack(bool added)
    {
        var setup = await AtStep2(Remote);
        var music = Pick(setup, "/srv/music");
        _server.LostAndAdded = added;
        await music.DoneCommand.ExecuteAsync(null);
        Assert.True(setup.Down);
        await setup.TryAgainCommand.ExecuteAsync(null);
        Assert.True(setup.Down);

        _server.Down = false;
        await setup.TryAgainCommand.ExecuteAsync(null);
        if (added)
        {
            Assert.Null(_shell.Setup);
            Assert.IsType<HomePageViewModel>(_shell.CurrentPage);
            return;
        }
        Assert.Same(setup, _shell.Setup);
        Assert.True(setup.IsMusicForm);
        Assert.Null(music.Message);
        Assert.True(music.DoneCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task AddMusicLaterOpensHomeAndAddsNothing()
    {
        var setup = await AtStep2(Remote);
        Pick(setup, "/srv/music");
        setup.LaterCommand.Execute(null);
        Assert.Null(_shell.Setup);
        Assert.True(_shell.IsSignedIn);
        Assert.False(_shell.ShowsSignIn);
        Assert.IsType<HomePageViewModel>(_shell.CurrentPage);
        Assert.Empty(_server.Folders);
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
