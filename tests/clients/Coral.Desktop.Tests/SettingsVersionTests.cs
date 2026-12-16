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

    [Fact]
    public void TheAppRowIsThisBuildsVersion()
    {
        var page = new SettingsPageViewModel(_shell);
        var build = BuildInfo.Of(typeof(SettingsPageViewModel).Assembly);
        Assert.Equal(build.ToString(), page.AppVersion);
        Assert.Equal(File.ReadAllText(Path.Combine(RepoRoot(), "VERSION")).Trim(), build.Version);
        Assert.StartsWith(build.Version, page.AppVersion);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VERSION"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("VERSION not found");
    }
}
