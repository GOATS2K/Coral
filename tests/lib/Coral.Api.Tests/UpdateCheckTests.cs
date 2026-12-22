using System.Net;
using Coral.Api.Updates;
using Coral.Api.Workers;
using Coral.Configuration;
using Coral.Configuration.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>The server's daily update check (GET /api/version's latest) and the GitHub release source.</summary>
public class UpdateCheckTests
{
    private static readonly CoralVersion Server = new(1, 0, 0);

    private static (UpdateCheck Check, IReleaseSource Source) Make(Func<string?> release)
    {
        var source = Substitute.For<IReleaseSource>();
        source.LatestVersion(Arg.Any<CancellationToken>()).Returns(_ => release());
        return (new UpdateCheck(source, NullLogger<UpdateCheck>.Instance), source);
    }

    [Theory]
    [InlineData("v1.1.0", "1.1.0", true)]
    [InlineData("v1.0.0", "1.0.0", false)]
    [InlineData("v0.9.3", "0.9.3", false)]
    public async Task Run_LatestIsTheNewestRelease(string tag, string latest, bool newer)
    {
        var (check, _) = Make(() => tag);
        await check.Run(CancellationToken.None);
        Assert.Equal(latest, check.Latest);
        Assert.True(CoralVersion.TryParse(check.Latest, out var v));
        Assert.Equal(newer, v.IsNewerThan(Server));
    }

    /// <summary>
    /// A pre-release tag (v2.0.0-beta.1, Release workflow) is never offered: /releases/latest skips pre-releases, and
    /// even if one came back, its suffix is dropped, so it is never newer than the version it comes before.
    /// </summary>
    [Fact]
    public async Task Run_PreRelease_IsNotNewerThanItsVersion()
    {
        Assert.Equal("https://api.github.com/repos/GOATS2K/Coral/releases/latest", GitHubReleaseSource.Latest.ToString());
        var (check, _) = Make(() => "v2.0.0-beta.1");
        await check.Run(CancellationToken.None);
        Assert.Equal("2.0.0", check.Latest);
        Assert.True(CoralVersion.TryParse(check.Latest, out var latest));
        Assert.False(latest.IsNewerThan(new CoralVersion(2, 0, 0)));
    }

    [Fact]
    public async Task Run_Failure_LeavesLatestNull()
    {
        var source = Substitute.For<IReleaseSource>();
        source.LatestVersion(Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("offline"));
        var check = new UpdateCheck(source, NullLogger<UpdateCheck>.Instance);
        await check.Run(CancellationToken.None);
        Assert.Null(check.Latest);
    }

    [Fact]
    public async Task Run_FailureAfterASuccess_SetsLatestToNull()
    {
        var fail = false;
        var (check, _) = Make(() => fail ? throw new HttpRequestException("offline") : "v1.1.0");
        await check.Run(CancellationToken.None);
        Assert.Equal("1.1.0", check.Latest);
        fail = true;
        await check.Run(CancellationToken.None);
        Assert.Null(check.Latest);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nightly")]
    public async Task Run_NoReleaseOrNoVersion_IsNull(string? tag)
    {
        var (check, _) = Make(() => tag);
        await check.Run(CancellationToken.None);
        Assert.Null(check.Latest);
    }

    [Fact]
    public void OffReason_OnlyAReleaseBuildOutsideDevelopmentWithTheSetting()
    {
        var on = new UpdateCheckSettings();
        Assert.True(on.Enabled);
        Assert.Null(UpdateCheck.OffReason(true, Env(Environments.Production), on));
        Assert.NotNull(UpdateCheck.OffReason(false, Env(Environments.Production), on));
        Assert.NotNull(UpdateCheck.OffReason(true, Env(Environments.Development), on));
        Assert.NotNull(UpdateCheck.OffReason(true, Env(Environments.Production), new UpdateCheckSettings { Enabled = false }));
    }

    [Fact]
    public void ThisTestBuild_IsADebugBuild()
    {
#if DEBUG
        Assert.False(UpdateCheckWorker.ReleaseBuild);
#else
        Assert.True(UpdateCheckWorker.ReleaseBuild);
#endif
    }

    [Fact]
    public async Task Worker_InDevelopment_NeverCallsTheSource()
    {
        var time = new FakeTimeProvider();
        var (check, source) = Make(() => "v1.1.0");
        using var worker = Worker(check, Env(Environments.Development), time, new UpdateCheckSettings());
        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!;
        time.Advance(TimeSpan.FromDays(2));
        await source.DidNotReceiveWithAnyArgs().LatestVersion(default);
        Assert.Null(check.Latest);
    }

    [Fact]
    public async Task Worker_TurnedOff_NeverCallsTheSource()
    {
        var time = new FakeTimeProvider();
        var (check, source) = Make(() => "v1.1.0");
        using var worker = Worker(check, Env(Environments.Production), time, new UpdateCheckSettings { Enabled = false });
        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!;
        time.Advance(TimeSpan.FromDays(2));
        await source.DidNotReceiveWithAnyArgs().LatestVersion(default);
    }

    [Fact]
    public async Task Worker_On_ChecksAfterAMinuteThenDaily()
    {
        var time = new FakeTimeProvider();
        var calls = 0;
        var (check, _) = Make(() => { Interlocked.Increment(ref calls); return "v1.1.0"; });
        using var worker = Worker(check, Env(Environments.Production), time, new UpdateCheckSettings());
        await worker.StartAsync(CancellationToken.None);

        Assert.Equal(0, Volatile.Read(ref calls));
        await AdvanceUntil(time, UpdateCheckWorker.FirstCheck, () => Volatile.Read(ref calls) == 1);
        Assert.Equal("1.1.0", check.Latest);
        await AdvanceUntil(time, UpdateCheckWorker.Interval, () => Volatile.Read(ref calls) == 2);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task GitHub_ReadsTheTag()
    {
        var source = GitHub(HttpStatusCode.OK, """{"tag_name":"v1.1.0","name":"v1.1.0"}""", out var handler);
        Assert.Equal("v1.1.0", await source.LatestVersion(CancellationToken.None));
        Assert.Equal(GitHubReleaseSource.Latest, handler.Request!.RequestUri);
        Assert.Contains("Coral/1.0.0", handler.Request.Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task GitHub_NoRelease_IsNull()
    {
        var source = GitHub(HttpStatusCode.NotFound, """{"message":"Not Found"}""", out _);
        Assert.Null(await source.LatestVersion(CancellationToken.None));
    }

    [Fact]
    public async Task GitHub_ErrorOrBadAnswer_Throws()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            GitHub(HttpStatusCode.Forbidden, """{"message":"rate limit"}""", out _).LatestVersion(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            GitHub(HttpStatusCode.OK, """{"name":"x"}""", out _).LatestVersion(CancellationToken.None));
    }

    private static IHostEnvironment Env(string name)
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns(name);
        return env;
    }

    private static UpdateCheckWorker Worker(UpdateCheck check, IHostEnvironment env, TimeProvider time, UpdateCheckSettings settings) =>
        new(check, env, Options.Create(new ServerConfiguration { UpdateCheck = settings }), time, NullLogger<UpdateCheckWorker>.Instance)
        {
            IsReleaseBuild = true,
        };

    /// <summary>Moves the fake clock by <paramref name="by"/>, then waits for the check to run.</summary>
    /// <remarks>
    /// BackgroundService starts ExecuteAsync on the thread pool, so on a busy machine the worker can reach its delay
    /// or timer after the clock has moved; a fake timer created then waits for the next move. So while the check
    /// hasn't run, the clock moves by <paramref name="by"/> again every 500 ms. A check takes far less than that, so
    /// each step still runs one check.
    /// </remarks>
    private static async Task AdvanceUntil(FakeTimeProvider time, TimeSpan by, Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        var next = DateTime.UtcNow.AddMilliseconds(50);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "the update check did not run");
            if (DateTime.UtcNow >= next)
            {
                time.Advance(by);
                next = DateTime.UtcNow.AddMilliseconds(500);
            }
            await Task.Delay(10);
        }
    }

    private static GitHubReleaseSource GitHub(HttpStatusCode status, string body, out FakeHandler handler)
    {
        handler = new FakeHandler(status, body);
        var http = new HttpClient(handler);
        GitHubReleaseSource.Configure(http, new BuildInfo("1.0.0", null, null));
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(GitHubReleaseSource.ClientName).Returns(http);
        return new GitHubReleaseSource(clients);
    }

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
