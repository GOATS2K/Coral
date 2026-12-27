using System.Security.Claims;
using Coral.Api.Controllers;
using Coral.Api.Workers;
using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Integrations;
using Coral.Services;
using Coral.Services.Helpers;
using Coral.Services.LastFm;
using Coral.TestProviders;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>Connecting to Last.fm, and the plays that go there: each once, to its own user's account.</summary>
public class ScrobbleWorkerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeLastFm _lastFm = new();
    private readonly ScrobbleQueue _queue = new(FakeLastFm.Key);
    private readonly Lines _log = new();
    private ScrobbleWorker? _worker;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private sealed class Lines : ILoggerProvider, ILogger<ScrobbleWorker>, ILogger<LastFmController>
    {
        public List<string> All { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> text) => All.Add($"{level}: {text(state, e)} {e}");
        public void Dispose() { }
    }

    /// <summary>Set for a started worker: each context then opens its own connection, as two threads can't use one.</summary>
    private string? _shared;

    private CoralDbContext NewContext() => new(new DbContextOptionsBuilder<CoralDbContext>()
        .UseSqlite(_shared == null ? TestDatabase.Context.Database.GetDbConnection() : new SqliteConnection(_shared)).Options);

    /// <summary>The worker's work, once. A new worker is what a restart leaves.</summary>
    private Task Run(bool restarted = false)
    {
        if (restarted || _worker == null)
        {
            var services = new ServiceCollection().AddScoped(_ => NewContext()).AddSingleton(_queue).AddSingleton<TimeProvider>(_time)
                .AddScoped<LastFmAccounts>().BuildServiceProvider();
            _worker = new ScrobbleWorker(_queue, _lastFm.Client, FakeLastFm.Key, services.GetRequiredService<IServiceScopeFactory>(), _time, _log);
        }
        return _worker.RunOnce(default);
    }

    private LastFmController Api(Guid user, LastFmKey? key = null) =>
        new(new LastFmAccounts(NewContext(), _queue, _time), _lastFm.Client, key ?? FakeLastFm.Key, _queue, _time, _log)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())], "test")) },
            },
        };

    private async Task<LastFmDto> Status(Guid user, LastFmKey? key = null) =>
        Assert.IsType<LastFmDto>(Assert.IsType<OkObjectResult>((await Api(user, key).LastFmStatus()).Result).Value);

    private HistoryService History()
    {
        var context = NewContext();
        return new HistoryService(context, Substitute.For<ILibraryService>(), _queue, new MemoryCache(new MemoryCacheOptions()), _time,
            new AlbumMappingHelper(context), new FavoritedMappingHelper(context));
    }

    /// <summary>A play as the apps report it: when it starts, then what was heard.</summary>
    private async Task<Guid> Play(Guid user, Track track, DateTime startedAt, int heard = 9999)
    {
        var id = Guid.NewGuid();
        await History().LogPlay(user, null, track.Id, startedAt, playId: id);
        if (heard > 0) await History().UpdateListened(user, id, heard);
        return id;
    }

    /// <summary>A user who allowed Coral on Last.fm's page.</summary>
    private async Task<Guid> Connected(string name)
    {
        var user = TestDatabase.SignIn(name);
        await Connect(user, name);
        return user;
    }

    private async Task Connect(Guid user, string lastFmName)
    {
        Assert.IsType<OkObjectResult>((await Api(user).ConnectLastFm(default)).Result);
        _lastFm.Allowed = lastFmName;
        await Run();
        _lastFm.Allowed = null;
        Assert.Equal((LastFmState.Connected, lastFmName), await StateOf(user));
    }

    private async Task<(LastFmState State, string? Username)> StateOf(Guid user)
    {
        var s = await Status(user);
        return (s.State, s.Username);
    }

    private long Unix(DateTime at) => new DateTimeOffset(at).ToUnixTimeSeconds();

    private async Task Later(TimeSpan time)
    {
        _time.Advance(time);
        await Run();
    }

    // Connecting

    [Fact]
    public async Task Connecting_WaitsForThePage_ThenShowsTheAccount()
    {
        var user = TestDatabase.SignIn("alice");
        Assert.Equal(LastFmState.NotConnected, (await Status(user)).State);

        var answer = Assert.IsType<LastFmConnectDto>(Assert.IsType<OkObjectResult>((await Api(user).ConnectLastFm(default)).Result).Value);
        Assert.Equal("https://www.last.fm/api/auth/?api_key=api-key-0123&token=token-1", answer.Url);
        await Run();
        Assert.Equal(LastFmState.Waiting, (await Status(user)).State);

        _lastFm.Allowed = "alice_fm";
        await Later(ScrobbleWorker.SignInCheck);
        Assert.Equal((LastFmState.Connected, "alice_fm"), await StateOf(user));
    }

    [Fact]
    public async Task Connecting_CancelledOrNeverAllowed_IsNotConnected()
    {
        var user = TestDatabase.SignIn("alice");
        await Api(user).ConnectLastFm(default);
        await Api(user).DisconnectLastFm();
        _lastFm.Allowed = "alice_fm";
        await Run();
        Assert.Equal(LastFmState.NotConnected, (await Status(user)).State);

        _lastFm.Allowed = null;
        await Api(user).ConnectLastFm(default);
        await Later(LastFmController.SignInTime);
        Assert.Equal(LastFmState.NotConnected, (await Status(user)).State);
    }

    [Theory]
    [InlineData(FakeLastFm.Trouble.Offline)]
    [InlineData(FakeLastFm.Trouble.RequestLost)]
    [InlineData(FakeLastFm.Trouble.WebPage)]
    public async Task Connecting_WithoutLastFm_Answers424(FakeLastFm.Trouble trouble)
    {
        _lastFm.Now = trouble;
        var user = TestDatabase.SignIn("alice");
        Assert.Equal(424, Assert.IsType<ObjectResult>((await Api(user).ConnectLastFm(default)).Result).StatusCode);
        Assert.Equal(LastFmState.NotConnected, (await Status(user)).State);
    }

    [Fact]
    public async Task WithoutAKey_LastFmIsUnavailable()
    {
        var user = TestDatabase.SignIn("alice");
        Assert.Equal(LastFmState.Unavailable, (await Status(user, new LastFmKey("", ""))).State);
        Assert.IsType<ConflictObjectResult>((await Api(user, new LastFmKey("", "")).ConnectLastFm(default)).Result);
        Assert.Empty(_lastFm.Methods);
    }

    // Sending

    [Fact]
    public async Task APlayThatCounts_IsSentOnce_WithItsStartTime()
    {
        var user = await Connected("alice");
        await TestDatabase.Context.Tracks.Where(t => t.Id == TestDatabase.Believe.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.TrackNumber, 2).SetProperty(t => t.OwnAlbumArtistTag, "Various Artists"));
        var at = Now;
        var id = await Play(user, TestDatabase.Believe, at, heard: 3);
        await Run();
        Assert.Empty(_lastFm.Plays);

        // Two reports at once, and more later: the play counts once.
        await History().UpdateListened(user, id, 150);
        await History().UpdateListened(user, id, 160);
        await Run();
        await Run(restarted: true);

        var play = Assert.Single(_lastFm.Plays);
        Assert.Equal(("alice", "Tatora", "Believe", Unix(at)), (play.User, play.Artist, play.Track, play.Timestamp));
        Assert.Equal((TestDatabase.BelieveBlankPagesSingle.Name, "2", "Various Artists", $"{TestDatabase.Believe.DurationInSeconds}"),
            (play.Fields["album"], play.Fields["trackNumber"], play.Fields["albumArtist"], play.Fields["duration"]));
    }

    [Theory]
    [InlineData("Malaky & Satl", "Malaky & Satl")]
    [InlineData("Lenzman feat. Fox", "Lenzman feat. Fox")]
    [InlineData("", "Tatora, Lenzman")]
    [InlineData(null, "Tatora, Lenzman")]
    public async Task TheArtist_IsTheFilesTag_ElseTheMainArtists(string? tag, string expected)
    {
        var user = await Connected("alice");
        var db = TestDatabase.Context;
        var track = TestDatabase.Believe;
        track.ArtistTag = tag;
        track.Artists.Add(TestDatabase.LenzmanAsMain);
        track.Artists.Add(TestDatabase.FoxAsGuest);
        await db.SaveChangesAsync();
        await db.Set<TrackArtist>().Where(a => a.TracksId == track.Id && a.ArtistsId == TestDatabase.LenzmanAsMain.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.AppearanceOrder, 1));

        await Play(user, track, Now);
        await Run();

        Assert.Equal(expected, Assert.Single(_lastFm.NowPlaying).Artist);
        Assert.Equal(expected, Assert.Single(_lastFm.Plays).Artist);
    }

    [Fact]
    public async Task NowPlaying_IsTheNewestTrack_WhileItPlays()
    {
        var user = await Connected("alice");
        await Play(user, TestDatabase.Believe, Now, heard: 0);
        await Play(user, TestDatabase.BlankPages, Now, heard: 0);
        await Run();
        Assert.Equal("Blank Pages", Assert.Single(_lastFm.NowPlaying).Track);

        // Not one that is over, nor one from hours ago, nor a user who isn't connected.
        await TestDatabase.Context.Tracks.ExecuteUpdateAsync(s => s.SetProperty(t => t.DurationInSeconds, 60));
        await Play(user, TestDatabase.Believe, Now.AddMinutes(-2), heard: 0);
        await Run();
        await Play(user, TestDatabase.Believe, Now.AddHours(-3), heard: 0);
        await Play(TestDatabase.SignIn("bob"), TestDatabase.Believe, Now, heard: 0);
        await Run();
        Assert.Single(_lastFm.NowPlaying);
    }

    [Fact]
    public async Task OnlyPlaysLastFmTakes_AreSent()
    {
        var user = await Connected("alice");
        _time.Advance(TimeSpan.FromDays(20));
        await TestDatabase.Context.Tracks.Where(t => t.Id == TestDatabase.BlankPages.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.DurationInSeconds, 30));
        await Play(user, TestDatabase.BlankPages, Now);                       // 30 seconds long
        await Play(user, TestDatabase.Believe, Now.AddDays(-14).AddMinutes(-1)); // too old
        await Play(user, TestDatabase.Believe, Now, heard: 40);               // skipped
        await History().LogPlay(user, null, TestDatabase.Believe.Id, Now);    // an old app: no listened time
        await Play(user, TestDatabase.Fuwarin, Now.AddDays(-14).AddMinutes(1));
        await Run();
        Assert.Equal(TestDatabase.Fuwarin.Title, Assert.Single(_lastFm.Plays).Track);
    }

    [Fact]
    public async Task APlayWithoutATitle_DoesntBlockTheOthers()
    {
        var user = await Connected("alice");
        await TestDatabase.Context.Tracks.Where(t => t.Id == TestDatabase.BlankPages.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.Title, ""));
        await Play(user, TestDatabase.BlankPages, Now);
        await Play(user, TestDatabase.Believe, Now.AddMinutes(1));
        await Run();
        Assert.Equal("Believe", Assert.Single(_lastFm.Plays).Track);
    }

    [Fact]
    public async Task TwoUsers_EachPlayGoesToItsOwnAccount_AndOneFailureStopsNobody()
    {
        var alice = await Connected("alice");
        var bob = await Connected("bob");
        await Play(alice, TestDatabase.Believe, Now);
        await Play(bob, TestDatabase.BlankPages, Now);
        _lastFm.Revoked.Add("alice");
        await Run();

        Assert.Equal(("bob", "Blank Pages"), (Assert.Single(_lastFm.Plays).User, _lastFm.Plays[0].Track));
        Assert.Equal((LastFmState.Disconnected, "alice"), await StateOf(alice));

        // The same account again: the play that waited goes there.
        _lastFm.Revoked.Clear();
        _time.Advance(TimeSpan.FromHours(2));
        await Connect(alice, "alice");
        Assert.Equal([("bob", "Blank Pages"), ("alice", "Believe")], _lastFm.Plays.Select(p => (p.User, p.Track)));
    }

    // Once, and never lost

    [Fact]
    public async Task Offline_PlaysWait_AndAllGoOldestFirst()
    {
        var user = await Connected("alice");
        // Last.fm hides this user's plays: a play that never left must not count as sent.
        _lastFm.HidesPlays = true;
        _lastFm.Now = FakeLastFm.Trouble.Offline;
        var start = Now;
        for (var i = 0; i < 120; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(6));
            await Play(user, TestDatabase.Believe, Now);
            if (i % 10 == 0) await Run();
        }
        Assert.Empty(_lastFm.Plays);

        _lastFm.Now = FakeLastFm.Trouble.None;
        await Later(ScrobbleWorker.RetryDelay);
        Assert.Equal(Enumerable.Range(1, 120).Select(i => Unix(start.AddMinutes(6 * i))), _lastFm.Plays.Select(p => p.Timestamp));
        Assert.Equal(3, _lastFm.Methods.Count(m => m == "track.scrobble") - 12);
        Assert.Single(_log.All, l => l.StartsWith("Warning"));
    }

    [Theory]
    [InlineData(FakeLastFm.Trouble.AnswerLost)]
    [InlineData(FakeLastFm.Trouble.RequestLost)]
    [InlineData(FakeLastFm.Trouble.WebPage)]
    public async Task NoAnswer_LastFmIsAskedFirst_AndHasEachPlayOnce(FakeLastFm.Trouble trouble)
    {
        var user = await Connected("alice");
        var start = Now;
        for (var i = 0; i < 5; i++) await Play(user, TestDatabase.Believe, start.AddMinutes(-10 * i));
        await TestDatabase.Context.UserIntegrations.ExecuteUpdateAsync(s => s.SetProperty(i => i.Config, i => i.Config.Replace("2026-12-26", "2026-12-25")));
        _lastFm.Now = trouble;
        await Run();
        Assert.All(await TestDatabase.Context.TrackPlays.AsNoTracking().ToListAsync(), p => Assert.Equal(ScrobbleState.Sending, p.Scrobble));

        _lastFm.Now = FakeLastFm.Trouble.None;
        await Later(ScrobbleWorker.RetryDelay);
        await Run(restarted: true);
        Assert.Equal(Enumerable.Range(0, 5).Select(i => Unix(start.AddMinutes(-10 * (4 - i)))), _lastFm.Plays.Select(p => p.Timestamp));
        Assert.All(await TestDatabase.Context.TrackPlays.AsNoTracking().ToListAsync(), p => Assert.Equal(ScrobbleState.Done, p.Scrobble));
    }

    [Fact]
    public async Task StoppedBeforeTheAnswer_WaitsForLastFmToShowThePlay()
    {
        var user = await Connected("alice");
        await Play(user, TestDatabase.Believe, Now);
        _lastFm.Now = FakeLastFm.Trouble.AnswerLost;
        await Run();
        _lastFm.Now = FakeLastFm.Trouble.None;

        // Right after the start again, Last.fm may not show it yet.
        await Run(restarted: true);
        Assert.DoesNotContain("user.getRecentTracks", _lastFm.Methods);
        await Later(ScrobbleWorker.SettleTime);
        Assert.Contains("user.getRecentTracks", _lastFm.Methods);
        Assert.Single(_lastFm.Plays);
    }

    [Fact]
    public async Task NoAnswer_AndHiddenPlays_NeverSendsTwice()
    {
        var user = await Connected("alice");
        await Play(user, TestDatabase.Believe, Now);
        _lastFm.Now = FakeLastFm.Trouble.AnswerLost;
        await Run();
        _lastFm.Now = FakeLastFm.Trouble.None;
        _lastFm.HidesPlays = true;
        await Later(ScrobbleWorker.RetryDelay);
        Assert.Single(_lastFm.Plays);
        Assert.Equal(ScrobbleState.Done, (await TestDatabase.Context.TrackPlays.AsNoTracking().SingleAsync()).Scrobble);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(29)]
    [InlineData(16)]
    public async Task AnError_IsTriedAgain(int code)
    {
        var user = await Connected("alice");
        await Play(user, TestDatabase.Believe, Now);
        _lastFm.Error = code;
        await Run();
        _lastFm.Error = null;
        await Run(); // too early
        Assert.Empty(_lastFm.Plays);
        await Later(ScrobbleWorker.RetryDelay);
        Assert.Single(_lastFm.Plays);
    }

    [Fact]
    public async Task TheDaysLimit_KeepsTheRestForLater()
    {
        var user = await Connected("alice");
        for (var i = 0; i < 4; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(5));
            await Play(user, TestDatabase.Believe, Now);
        }
        _lastFm.Limit = 3;
        await Run();
        Assert.Equal(3, _lastFm.Plays.Count);
        _lastFm.Limit = 10;
        await Later(ScrobbleWorker.LimitDelay);
        Assert.Equal(4, _lastFm.Plays.Select(p => p.Timestamp).Distinct().Count());
        Assert.Equal(4, _lastFm.Plays.Count);
    }

    // The offer, and another account

    [Fact]
    public async Task TheOffer_CountsTheOldPlays_AndSendsThemOnlyAfterAYes()
    {
        var alice = TestDatabase.SignIn("alice");
        var bob = TestDatabase.SignIn("bob");
        foreach (var user in new[] { alice, bob })
        {
            await Play(user, TestDatabase.Believe, Now.AddDays(-15));
            await Play(user, TestDatabase.Believe, Now.AddDays(-13));
            await Play(user, TestDatabase.BlankPages, Now.AddDays(-1));
            await Play(user, TestDatabase.BlankPages, Now.AddDays(-1).AddHours(1), heard: 5);
        }
        await Connect(alice, "alice");
        await Connect(bob, "bob");
        _time.Advance(TimeSpan.FromMinutes(5));
        await Play(alice, TestDatabase.Fuwarin, Now);
        await Run();
        Assert.Equal(TestDatabase.Fuwarin.Title, Assert.Single(_lastFm.Plays).Track);
        var offer = await Status(alice);
        Assert.Equal((2, 14), (offer.RecentPlays, offer.RecentDays));

        Assert.IsType<NoContentResult>(await Api(alice).AnswerLastFmOffer(new LastFmRecentPlaysRequest { Send = true }));
        Assert.IsType<NoContentResult>(await Api(bob).AnswerLastFmOffer(new LastFmRecentPlaysRequest { Send = false }));
        await Run();

        Assert.Equal([TestDatabase.Fuwarin.Title, "Believe", "Blank Pages"], _lastFm.Plays.Select(p => p.Track));
        Assert.All(_lastFm.Plays, p => Assert.Equal("alice", p.User));
        Assert.Null((await Status(alice)).RecentPlays);
        Assert.Null((await Status(bob)).RecentPlays);
        Assert.IsType<ConflictObjectResult>(await Api(alice).AnswerLastFmOffer(new LastFmRecentPlaysRequest { Send = true }));
    }

    [Fact]
    public async Task Disconnected_NothingIsSent_AndAnotherAccountGetsNoOldPlay()
    {
        var user = await Connected("alice");
        await Play(user, TestDatabase.Believe, Now);
        _lastFm.Now = FakeLastFm.Trouble.AnswerLost;
        await Run();
        _lastFm.Now = FakeLastFm.Trouble.None;
        await Api(user).DisconnectLastFm();
        Assert.Equal(LastFmState.NotConnected, (await Status(user)).State);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Play(user, TestDatabase.BlankPages, Now);
        await Run();
        Assert.Single(_lastFm.Plays);

        _time.Advance(TimeSpan.FromMinutes(5));
        await Connect(user, "someone_else");
        await Api(user).AnswerLastFmOffer(new LastFmRecentPlaysRequest { Send = true });
        await Later(ScrobbleWorker.RetryDelay);
        // The yes sends what was never sent. The play alice's account got stays only there.
        Assert.Equal([("alice", "Believe"), ("someone_else", "Blank Pages")], _lastFm.Plays.Select(p => (p.User, p.Track)));
    }

    [Fact]
    public async Task DisconnectingInTheMiddle_StopsTheNextBatch()
    {
        var user = await Connected("alice");
        for (var i = 0; i < 60; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(5));
            await Play(user, TestDatabase.Believe, Now);
        }
        _lastFm.OnScrobble = () => Api(user).DisconnectLastFm();
        await Run();
        Assert.Equal(50, _lastFm.Plays.Count);
    }

    [Fact]
    public async Task TheConfiguration_NeverShowsTheKey_AndASaveKeepsIt()
    {
        // The scratch configuration of this test run
        var config = new Coral.Configuration.Models.ServerConfiguration();
        ApplicationConfiguration.GetConfiguration().Bind(config);
        config.LastFm = new() { ApiKey = "api-key-0123", SharedSecret = FakeLastFm.Secret };
        File.SetLastWriteTimeUtc(ApplicationConfiguration.ConfigurationFile, DateTime.UtcNow.AddHours(-1));
        ApplicationConfiguration.WriteConfiguration(config);
        for (var i = 0; i < 200 && ApplicationConfiguration.GetConfiguration()["LastFm:ApiKey"] != "api-key-0123"; i++) await Task.Delay(50);
        Assert.Equal(FakeLastFm.Secret, ApplicationConfiguration.GetConfiguration()["LastFm:SharedSecret"]);

        var api = new ConfigurationController();
        var shown = Assert.IsType<Coral.Configuration.Models.ServerConfiguration>(Assert.IsType<OkObjectResult>(api.GetConfiguration().Result).Value);
        Assert.Equal(("", ""), (shown.LastFm.ApiKey, shown.LastFm.SharedSecret));
        Assert.IsType<NoContentResult>(api.UpdateConfiguration(shown));
        Assert.Contains(FakeLastFm.Secret, File.ReadAllText(ApplicationConfiguration.ConfigurationFile));
    }

    // Never slower, never leaked

    [Fact]
    public async Task ALastFmThatNeverAnswers_DoesntSlowAPlay()
    {
        var user = await Connected("alice");
        _lastFm.Hold = new TaskCompletionSource().Task;
        await Play(user, TestDatabase.Believe, Now);
        var stuck = Run();
        await Task.Delay(50);
        Assert.False(stuck.IsCompleted);

        // Its own connection isn't needed: the queue takes the play at once.
        var before = System.Diagnostics.Stopwatch.StartNew();
        await Play(user, TestDatabase.BlankPages, Now).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(before.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task TheWorker_WakesForAPlay_AndStops()
    {
        var user = await Connected("alice");
        _shared = $"Data Source=scrobbles-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        using var open = new SqliteConnection(_shared); // the database lives as long as this
        open.Open();
        ((SqliteConnection)TestDatabase.Context.Database.GetDbConnection()).BackupDatabase(open);
        await _worker!.StartAsync(default);
        await Task.Delay(100);
        await Play(user, TestDatabase.Believe, Now);
        for (var i = 0; i < 100 && _lastFm.Plays.Count == 0; i++) await Task.Delay(50);
        await _worker.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(_lastFm.Plays);
    }

    [Fact]
    public async Task NoAnswerAndNoLogLine_HasTheKeyOrTheSession()
    {
        var user = await Connected("alice");
        await Play(user, TestDatabase.Believe, Now);
        _lastFm.Now = FakeLastFm.Trouble.AnswerLost;
        await Run();
        _lastFm.Now = FakeLastFm.Trouble.None;
        _lastFm.Revoked.Add("alice");
        await Later(ScrobbleWorker.RetryDelay);
        _lastFm.Now = FakeLastFm.Trouble.Offline;
        await Api(user).ConnectLastFm(default);

        var said = string.Join("\n", _log.All) + System.Text.Json.JsonSerializer.Serialize(await Status(user))
            + FakeLastFm.Key + new LastFmSession("alice", FakeLastFm.SessionOf("alice")) + new LastFmSignIn("token-1", default);
        Assert.NotEmpty(_log.All);
        foreach (var secret in new[] { FakeLastFm.Secret, FakeLastFm.Key.ApiKey, FakeLastFm.SessionOf("alice"), "token-1" }) Assert.DoesNotContain(secret, said);
    }
}
