using System.Net;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Settings › About: the app's and the server's version.</summary>
public class SettingsVersionTests
{
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();

    public SettingsVersionTests()
    {
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-version-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static readonly DateTimeOffset Noon = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static string Day => Noon.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<SettingsPageViewModel> Loaded()
    {
        var page = new SettingsPageViewModel(_shell);
        await page.EnsureLoaded();
        return page;
    }

    [Fact]
    public async Task TheServerRowShowsVersionShortCommitAndDate()
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = "0.2.0", Commit = "39acfc7d2b1e4f0a9c8b", Date = Noon });
        var page = await Loaded();
        Assert.Equal($"0.2.0 · 39acfc7 · {Day}", page.ServerVersion);
        Assert.Equal("tester", page.Username);
    }

    [Fact]
    public async Task AServerBuiltWithoutGitShowsTheVersionAlone()
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = "0.2.0" });
        Assert.Equal("0.2.0", (await Loaded()).ServerVersion);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "Older version")]
    [InlineData(HttpStatusCode.InternalServerError, "Unknown")]
    [InlineData(null, "Offline")]
    public async Task AFailureShowsInTheRowAndTheRestOfThePageLoads(HttpStatusCode? status, string text)
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, status));
        var page = await Loaded();
        Assert.Equal(text, page.ServerVersion);
        Assert.Equal("tester", page.Username);
        Assert.Null(page.Error);
    }

    [Theory]
    [InlineData("0.2.0", "0.3.0", "Server update available: 0.3.0")]
    [InlineData("0.2.0", "1.0.0", "Server update available: 1.0.0")]
    [InlineData("0.2.0", "0.2.1", "Server update available: 0.2.1")]
    [InlineData("0.2.0", "v0.3.0", "Server update available: v0.3.0")]
    [InlineData("0.2.0-beta.1", "0.3.0+abc", "Server update available: 0.3.0+abc")]
    [InlineData("0.2.0", "0.2.0", "")]
    [InlineData("0.2.0", "v0.2.0", "")]
    [InlineData("0.3.0", "0.2.0", "")]
    [InlineData("1.0.0", "0.9.9", "")]
    [InlineData("0.2.0", null, "")]
    [InlineData("0.2.0", "", "")]
    [InlineData("0.2.0", "next", "")]
    [InlineData("0.2.0", "1.0", "")]
    [InlineData("dev", "0.3.0", "")]
    public async Task TheUpdateLineShowsOnlyForANewerRelease(string version, string? latest, string line)
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = version, Latest = latest });
        var page = await Loaded();
        Assert.Equal(line, page.ServerUpdate);
        Assert.Equal(line.Length > 0, page.HasServerUpdate);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(null)]
    public async Task AFailureShowsNoUpdateLine(HttpStatusCode? status)
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, status));
        var page = await Loaded();
        Assert.Equal("", page.ServerUpdate);
        Assert.False(page.HasServerUpdate);
    }

    [Fact]
    public async Task AReloadThatFailsClearsTheUpdateLine()
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = "0.2.0", Latest = "0.2.1" });
        var page = await Loaded();
        Assert.True(page.HasServerUpdate);

        _api.ServerVersion(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, null));
        await page.Reload();
        Assert.Equal("Offline", page.ServerVersion);
        Assert.Equal("", page.ServerUpdate);
        Assert.False(page.HasServerUpdate);
    }

    /// <summary>The bubble on the user's circle: for admins, who can update the server, and never for the built-in server.</summary>
    [Fact]
    public async Task ANewerServerReleaseShowsTheBubbleToAdmins()
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = "0.2.0", Latest = "0.2.1" });
        await _shell.CheckServerUpdate();
        Assert.False(_shell.Updates.HasNotice);
        _shell.IsAdmin = true;
        Assert.True(_shell.Updates.HasNotice);
        _shell.OnThisComputer = true;
        Assert.False(_shell.Updates.HasNotice);
        _shell.OnThisComputer = false;

        // The server has its update: Settings reads the new version, and the bubble goes.
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = "0.2.1", Latest = "0.2.1" });
        await Loaded();
        Assert.False(_shell.Updates.HasNotice);
    }

    [Fact]
    public void WhileItLoadsThereIsNoUpdateLine() => Assert.False(new SettingsPageViewModel(_shell).HasServerUpdate);

    [Fact]
    public void TheAppRowIsThisBuildsVersion()
    {
        var page = new SettingsPageViewModel(_shell);
        var build = BuildInfo.Of(typeof(SettingsPageViewModel).Assembly);
        Assert.Equal(build.ToString(), page.AppVersion);
        Assert.Equal(File.ReadAllText(Path.Combine(RepoRoot(), "VERSION")).Trim(), build.Version);
        Assert.StartsWith(build.Version, page.AppVersion);
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("VERSION not found");
    }

    /// <summary>The real client with a cache: the version is never served from it, so an unreachable server reads Offline.</summary>
    [Fact]
    public async Task TheVersionIsNeverServedFromTheCache()
    {
        var handler = new FlakyHandler();
        var cache = Path.Combine(TestTemp.Root, "coral-version-cache", Guid.NewGuid().ToString("N"));
        var served = 0;
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, handler, cache, () => served++);

        Assert.Equal("0.2.0", (await api.ServerVersion()).Version);
        Assert.Empty(await api.RecentlyAddedAlbums());

        handler.Down = true;
        var e = await Assert.ThrowsAsync<CoralApiException>(() => api.ServerVersion());
        Assert.True(e.Unreachable);
        Assert.Equal("Offline", SettingsPageViewModel.ServerVersionError(e));
        // A cached call still answers from the cache, so the cache was in use.
        Assert.Empty(await api.RecentlyAddedAlbums());
        Assert.Equal(1, served);
    }

    /// <summary>Track details shows the saved answer offline. A drag has to know the file as it is now.</summary>
    [Fact]
    public async Task TheFileForADragIsNeverServedFromTheCache()
    {
        var handler = new FlakyHandler();
        var cache = Path.Combine(TestTemp.Root, "coral-file-cache", Guid.NewGuid().ToString("N"));
        var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, handler, cache);
        var id = Guid.Empty;
        await api.TrackFileInfo(id);
        await api.TrackFileNow(id);

        handler.Down = true;
        Assert.Equal("a.flac", (await api.TrackFileInfo(id)).FileName);
        Assert.True((await Assert.ThrowsAsync<CoralApiException>(() => api.TrackFileNow(id))).Unreachable);
    }

    private sealed class FlakyHandler : HttpMessageHandler
    {
        public bool Down { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("Connection refused");
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/tracks/00000000-0000-0000-0000-000000000000/file-info" => """{"fileName":"a.flac","sizeInBytes":1}""",
                "/api/version" => """{"version":"0.2.0","commit":"39acfc7d2b1e4f0a9c8b","date":"2026-12-15T12:00:00Z"}""",
                "/api/albums/recently-added" => "[]",
                _ => null,
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") });
        }
    }

    /// <summary>Task 438: with the built-in server, its update is the app's own, which Settings › Updates shows. One notice.</summary>
    [Fact]
    public async Task TheBuiltInServerShowsNoServerUpdateLine()
    {
        _api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto { Version = "0.2.0", Latest = "0.3.0" });
        var page = await Loaded();
        Assert.True(page.ShowServerUpdate);
        _shell.OnThisComputer = true;
        Assert.True(page.HasServerUpdate);
        Assert.False(page.ShowServerUpdate);
    }
}
