using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Plays with an id, their listened time, and which plays count in the lists.</summary>
public class HistoryListenedTests : TransactionTestBase
{
    private readonly ILibraryService _libraryService = Substitute.For<ILibraryService>();
    private readonly IPlaybackService _playbackService = Substitute.For<IPlaybackService>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public HistoryListenedTests(DatabaseFixture fixture) : base(fixture)
    {
        _libraryService.GetRecommendationsForAlbum(Arg.Any<Guid>()).Returns(_ => new List<AlbumRecommendationDto>());
    }

    private IHistoryService Service(CoralDbContext? context = null)
    {
        context ??= TestDatabase.Context;
        return new HistoryService(context, _libraryService, _playbackService,
            new MemoryCache(new MemoryCacheOptions()), _time,
            new ArtworkMappingHelper(context), new FavoritedMappingHelper(context));
    }

    private async Task<User> CreateUser(string username)
    {
        var user = new User { Username = username, PasswordHash = "not-a-real-hash" };
        TestDatabase.Context.Users.Add(user);
        await TestDatabase.Context.SaveChangesAsync();
        return user;
    }

    private async Task<TrackPlay> AddPlay(User user, Track track, int? listened, DateTime? playedAt = null)
    {
        var play = new TrackPlay
        {
            UserId = user.Id, TrackId = track.Id, PlayedAt = playedAt ?? Now.AddHours(-1), ListenedSeconds = listened,
        };
        TestDatabase.Context.TrackPlays.Add(play);
        await TestDatabase.Context.SaveChangesAsync();
        return play;
    }

    private async Task<int?> Listened(Guid playId) =>
        await TestDatabase.Context.TrackPlays.AsNoTracking().Where(p => p.Id == playId)
            .Select(p => p.ListenedSeconds).SingleAsync();

    private record PlayCase(TrackPlay Play, bool Counts);

    private static SimpleAlbumDto Album(Guid id, string name) =>
        new() { Id = id, Name = name, Artists = new List<SimpleArtistDto>() };

    // Logging with an id

    [Fact]
    public async Task LogPlay_WithId_StoresThePlayUnderItWithZeroListened()
    {
        var user = await CreateUser("alice");
        var id = Guid.NewGuid();

        Assert.Equal(LogPlayResult.Logged, await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, playId: id));

        var play = Assert.Single(await TestDatabase.Context.TrackPlays.ToListAsync());
        Assert.Equal(id, play.Id);
        Assert.Equal(0, play.ListenedSeconds);
    }

    // The seed: the recommendation a play came from

    private async Task<TrackPlay> OnlyPlay() => Assert.Single(await TestDatabase.Context.TrackPlays.AsNoTracking().ToListAsync());

    [Fact]
    public async Task LogPlay_StoresTheSeedTrack_ApartFromThePlaylist()
    {
        var user = await CreateUser("alice");

        Assert.Equal(LogPlayResult.Logged, await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id,
            playId: Guid.NewGuid(), seed: new PlaySeed(TestDatabase.BlankPages.Id, null)));

        var play = await OnlyPlay();
        Assert.Equal(TestDatabase.BlankPages.Id, play.SeedTrackId);
        Assert.Null(play.SeedPlaylistId);
        Assert.Null(play.PlaylistId);
    }

    [Fact]
    public async Task LogPlay_SeedTrack_IsForgottenWhenTheTrackIsDeleted()
    {
        var user = await CreateUser("alice");
        var seed = TestDatabase.BlankPages.Id;

        await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, seed: new PlaySeed(seed, null));
        Assert.Equal(seed, (await OnlyPlay()).SeedTrackId);

        // In the database, as a rescan removes a track: the play stays and forgets its seed
        await TestDatabase.Context.Tracks.Where(t => t.Id == seed).ExecuteDeleteAsync();
        var play = await OnlyPlay();
        Assert.Equal(TestDatabase.Believe.Id, play.TrackId);
        Assert.Null(play.SeedTrackId);
    }

    [Fact]
    public async Task LogPlay_StoresTheSeedPlaylist_UntilItIsDeleted()
    {
        var user = await CreateUser("alice");
        var mix = new Playlist { Name = "Mix", Description = "", UserId = user.Id };
        TestDatabase.Context.Playlists.Add(mix);
        await TestDatabase.Context.SaveChangesAsync();

        await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, seed: new PlaySeed(null, mix.Id));
        Assert.Equal(mix.Id, (await OnlyPlay()).SeedPlaylistId);

        TestDatabase.Context.Playlists.Remove(mix);
        await TestDatabase.Context.SaveChangesAsync();
        Assert.Null((await OnlyPlay()).SeedPlaylistId);
    }

    [Fact]
    public async Task LogPlay_BothSeeds_IsRefused()
    {
        var user = await CreateUser("alice");

        Assert.Equal(LogPlayResult.TwoSeeds, await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id,
            seed: new PlaySeed(TestDatabase.BlankPages.Id, Guid.NewGuid())));
        Assert.Empty(await TestDatabase.Context.TrackPlays.ToListAsync());
    }

    [Fact]
    public async Task LogPlay_SeedsThatDontFit_AreDropped()
    {
        var user = await CreateUser("alice");
        var bob = await CreateUser("bob");
        var bobsMix = new Playlist { Name = "Bob's", Description = "", UserId = bob.Id };
        TestDatabase.Context.Playlists.Add(bobsMix);
        await TestDatabase.Context.SaveChangesAsync();

        // A radio's first track is its own seed; an unknown track; another user's playlist
        await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, seed: new PlaySeed(TestDatabase.Believe.Id, null));
        await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, seed: new PlaySeed(Guid.NewGuid(), null));
        await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, seed: new PlaySeed(null, bobsMix.Id));

        var plays = await TestDatabase.Context.TrackPlays.AsNoTracking().ToListAsync();
        Assert.Equal(3, plays.Count);
        Assert.All(plays, p => Assert.True(p.SeedTrackId == null && p.SeedPlaylistId == null));
    }

    [Fact]
    public async Task LogPlay_WithoutId_HasNoListenedTime()
    {
        var user = await CreateUser("alice");

        await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id);

        Assert.Null(Assert.Single(await TestDatabase.Context.TrackPlays.ToListAsync()).ListenedSeconds);
    }

    [Fact]
    public async Task LogPlay_SameIdTwice_ChangesNothing()
    {
        var user = await CreateUser("alice");
        var trackDto = new TrackDto { Id = TestDatabase.Believe.Id, Title = TestDatabase.Believe.Title };
        _libraryService.GetTrackDto(TestDatabase.Believe.Id).Returns(trackDto);
        var id = Guid.NewGuid();

        Assert.Equal(LogPlayResult.Logged, await Service().LogPlay(user.Id, null, TestDatabase.Believe.Id, playId: id));
        await Service().UpdateListened(user.Id, id, 50);
        Assert.Equal(LogPlayResult.AlreadyLogged,
            await Service().LogPlay(user.Id, null, TestDatabase.BlankPages.Id, Now.AddDays(-1), playId: id));

        var play = Assert.Single(await TestDatabase.Context.TrackPlays.AsNoTracking().ToListAsync());
        Assert.Equal(TestDatabase.Believe.Id, play.TrackId);
        Assert.Equal(50, play.ListenedSeconds);
        _playbackService.Received(1).RegisterPlayback(trackDto);
    }

    [Fact]
    public async Task LogPlay_IdOfAnotherUsersPlay_IsInUse()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        var id = Guid.NewGuid();
        await Service().LogPlay(alice.Id, null, TestDatabase.Believe.Id, playId: id);

        Assert.Equal(LogPlayResult.IdInUse, await Service().LogPlay(bob.Id, null, TestDatabase.Believe.Id, playId: id));
        Assert.Equal(alice.Id, Assert.Single(await TestDatabase.Context.TrackPlays.ToListAsync()).UserId);
    }

    // Listened time

    [Fact]
    public async Task UpdateListened_RaisesTheValue_CountedOnlyWhenItCrossesTheThreshold()
    {
        var user = await CreateUser("alice");
        var play = await AddPlay(user, TestDatabase.Believe, 0); // 269 s: counts at 135

        Assert.Equal(ListenedUpdate.Updated, await Service().UpdateListened(user.Id, play.Id, 134));
        Assert.Equal(134, await Listened(play.Id));
        Assert.Equal(ListenedUpdate.Counted, await Service().UpdateListened(user.Id, play.Id, 135));
        Assert.Equal(ListenedUpdate.Updated, await Service().UpdateListened(user.Id, play.Id, 200));
        Assert.Equal(200, await Listened(play.Id));
    }

    [Fact]
    public async Task UpdateListened_JumpPastTheThreshold_IsCounted()
    {
        var user = await CreateUser("alice");
        var play = await AddPlay(user, TestDatabase.Believe, 0);

        Assert.Equal(ListenedUpdate.Counted, await Service().UpdateListened(user.Id, play.Id, 260));
    }

    [Fact]
    public async Task UpdateListened_LowerOrSameValue_ChangesNothing()
    {
        var user = await CreateUser("alice");
        var play = await AddPlay(user, TestDatabase.Believe, 0);
        await Service().UpdateListened(user.Id, play.Id, 150);

        Assert.Equal(ListenedUpdate.Unchanged, await Service().UpdateListened(user.Id, play.Id, 150));
        Assert.Equal(ListenedUpdate.Unchanged, await Service().UpdateListened(user.Id, play.Id, 20));
        Assert.Equal(150, await Listened(play.Id));
    }

    [Fact]
    public async Task UpdateListened_AboveTheTracksLength_IsKept()
    {
        var user = await CreateUser("alice");
        var play = await AddPlay(user, TestDatabase.Believe, 0);

        await Service().UpdateListened(user.Id, play.Id, 500);

        Assert.Equal(500, await Listened(play.Id));
    }

    [Fact]
    public async Task UpdateListened_PlayWithoutListenedTime_GetsTheValue()
    {
        var user = await CreateUser("alice");
        var play = await AddPlay(user, TestDatabase.Believe, null);

        Assert.Equal(ListenedUpdate.Updated, await Service().UpdateListened(user.Id, play.Id, 10));
        Assert.Equal(10, await Listened(play.Id));
    }

    [Fact]
    public async Task UpdateListened_AnotherUsersPlayOrUnknownId_IsNotFound()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        var play = await AddPlay(alice, TestDatabase.Believe, 0);

        Assert.Equal(ListenedUpdate.NotFound, await Service().UpdateListened(bob.Id, play.Id, 200));
        Assert.Equal(ListenedUpdate.NotFound, await Service().UpdateListened(alice.Id, Guid.NewGuid(), 200));
        Assert.Equal(0, await Listened(play.Id));
    }

    // Which plays count, in SQL

    [Fact]
    public async Task CountedFilter_InSql_MatchesTheRule()
    {
        var user = await CreateUser("alice");
        var longTrack = TestDatabase.Zusterliefde;
        longTrack.DurationInSeconds = 600;
        await TestDatabase.Context.SaveChangesAsync();

        var plays = new List<PlayCase>
        {
            new(await AddPlay(user, TestDatabase.Believe, 134), false), // 269 s: half is 135
            new(await AddPlay(user, TestDatabase.Believe, 135), true),
            new(await AddPlay(user, TestDatabase.Believe, 136), true),
            new(await AddPlay(user, longTrack, 239), false), // 600 s: 4 minutes
            new(await AddPlay(user, longTrack, 240), true),
            new(await AddPlay(user, longTrack, 241), true),
            new(await AddPlay(user, longTrack, null), true),
            new(await AddPlay(user, longTrack, 0), false),
        };

        var counted = await TestDatabase.Context.TrackPlays.Where(PlayCounting.Counted).Select(p => p.Id).ToListAsync();

        Assert.Equal(plays.Where(p => p.Counts).Select(p => p.Play.Id).Order(), counted.Order());
    }

    // The lists

    [Fact]
    public async Task MostPlayedAlbums_UsesOnlyPlaysThatCount()
    {
        var user = await CreateUser("alice");
        // Three skips of A Little While Longer
        await AddPlay(user, TestDatabase.LilSouljah, 3);
        await AddPlay(user, TestDatabase.LilSouljah, 10);
        await AddPlay(user, TestDatabase.Zusterliefde, 0);
        // Two real plays of Believe / Blank Pages, one without a listened time
        await AddPlay(user, TestDatabase.Believe, 200);
        await AddPlay(user, TestDatabase.BlankPages, null);
        // One real play of A Little While Longer
        await AddPlay(user, TestDatabase.Zusterliefde, 152);

        var albums = await Service().GetMostPlayedAlbums(user.Id, 20);

        Assert.Equal([TestDatabase.BelieveBlankPagesSingle.Id, TestDatabase.ALittleWhileLonger.Id], albums.Select(a => a.Id));
    }

    [Fact]
    public async Task MostPlayedTracksByArtist_UsesOnlyPlaysThatCount()
    {
        var user = await CreateUser("alice");
        await AddPlay(user, TestDatabase.LilSouljah, 5);
        await AddPlay(user, TestDatabase.LilSouljah, 5);
        await AddPlay(user, TestDatabase.LilSouljah, 130, Now.AddDays(-3)); // 254 s: counts at 127
        await AddPlay(user, TestDatabase.Zusterliefde, 152, Now.AddDays(-2));
        await AddPlay(user, TestDatabase.Zusterliefde, null, Now.AddDays(-1));
        await AddPlay(user, TestDatabase.GimmeASec, 30); // only skipped

        var result = await Service().GetMostPlayedTracksByArtist(user.Id, TestDatabase.Lenzman.Id, 0, 5);

        Assert.NotNull(result);
        Assert.Equal([TestDatabase.Zusterliefde.Id, TestDatabase.LilSouljah.Id], result.Data.Select(t => t.Track.Id));
        Assert.Equal([2, 1], result.Data.Select(t => t.PlayCount));
        Assert.Equal(Now.AddDays(-3), result.Data[1].LastPlayedAt);
        Assert.Equal(2, result.TotalRecords);
    }

    [Fact]
    public async Task AlbumRecommendations_UseOnlyPlaysThatCount()
    {
        var user = await CreateUser("alice");
        // Skipped many times: no seed, and still a candidate
        for (var i = 0; i < 5; i++)
            await AddPlay(user, TestDatabase.Fuwarin, 4);
        // Listened once: the only seed
        await AddPlay(user, TestDatabase.Believe, 240);
        var fromRadio = Album(Guid.NewGuid(), "Like the skipped album");
        var unplayed = Album(Guid.NewGuid(), "Like the album listened to");
        _libraryService.GetRecommendationsForAlbum(TestDatabase.Radio.Id).Returns([new AlbumRecommendationDto { Album = fromRadio, SimilarityPercentage = 99 }]);
        _libraryService.GetRecommendationsForAlbum(TestDatabase.BelieveBlankPagesSingle.Id).Returns([
            new AlbumRecommendationDto { Album = unplayed, SimilarityPercentage = 80 },
            new AlbumRecommendationDto { Album = Album(TestDatabase.Radio.Id, TestDatabase.Radio.Name), SimilarityPercentage = 70 },
        ]);

        var result = await Service().GetAlbumRecommendations(user.Id, 20);

        Assert.Equal([unplayed.Id, TestDatabase.Radio.Id], result.Select(r => r.Album.Id));
        await _libraryService.DidNotReceive().GetRecommendationsForAlbum(TestDatabase.Radio.Id);
    }

    [Fact]
    public async Task AlbumRecommendations_OnlySkips_ReturnsEmpty()
    {
        var user = await CreateUser("alice");
        await AddPlay(user, TestDatabase.Believe, 3);
        _libraryService.GetRecommendationsForAlbum(TestDatabase.BelieveBlankPagesSingle.Id).Returns([
            new AlbumRecommendationDto { Album = Album(Guid.NewGuid(), "Similar"), SimilarityPercentage = 80 },
        ]);

        Assert.Empty(await Service().GetAlbumRecommendations(user.Id, 20));
    }

    [Fact]
    public async Task RecentlyPlayed_StillListsSkippedPlays()
    {
        var user = await CreateUser("alice");
        await AddPlay(user, TestDatabase.Believe, 3);

        var recent = await Service().GetRecentlyPlayed(user.Id, 10);

        Assert.Equal([TestDatabase.BelieveBlankPagesSingle.Id], recent.Select(r => r.Id));
    }
}

/// <summary>Two requests for the same play at once, each on its own connection to one database file.</summary>
public class HistoryListenedConcurrencyTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"coral-history-{Guid.NewGuid()}.db");
    private readonly TestDatabase _db;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

    public HistoryListenedConcurrencyTests()
    {
        _db = new TestDatabase(opt => opt.UseSqlite(ConnectionString));
    }

    private string ConnectionString => $"Data Source={_path};Default Timeout=30";

    private IHistoryService NewService()
    {
        var context = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite(ConnectionString).Options);
        var library = Substitute.For<ILibraryService>();
        return new HistoryService(context, library, Substitute.For<IPlaybackService>(),
            new MemoryCache(new MemoryCacheOptions()), _time,
            new ArtworkMappingHelper(context), new FavoritedMappingHelper(context));
    }

    private async Task<Guid> CreateUser()
    {
        var user = new User { Username = "alice", PasswordHash = "not-a-real-hash" };
        _db.Context.Users.Add(user);
        await _db.Context.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task TwoUpdatesAtOnce_KeepTheHigherValue_AndCountOnce()
    {
        var userId = await CreateUser();
        for (var i = 0; i < 50; i++)
        {
            var play = new TrackPlay { UserId = userId, TrackId = _db.Believe.Id, PlayedAt = _time.GetUtcNow().UtcDateTime, ListenedSeconds = 0 };
            _db.Context.TrackPlays.Add(play);
            await _db.Context.SaveChangesAsync();

            // 269 s: both values count, the higher must win
            var results = await Task.WhenAll(
                Task.Run(() => NewService().UpdateListened(userId, play.Id, 140)),
                Task.Run(() => NewService().UpdateListened(userId, play.Id, 200)));

            var stored = await _db.Context.TrackPlays.AsNoTracking().Where(p => p.Id == play.Id)
                .Select(p => p.ListenedSeconds).SingleAsync();
            Assert.Equal(200, stored);
            Assert.Equal(1, results.Count(r => r == ListenedUpdate.Counted));
        }
    }

    [Fact]
    public async Task TwoLogsWithTheSameIdAtOnce_StoreOnePlay()
    {
        var userId = await CreateUser();
        for (var i = 0; i < 20; i++)
        {
            var id = Guid.NewGuid();
            var results = await Task.WhenAll(
                Task.Run(() => NewService().LogPlay(userId, null, _db.Believe.Id, playId: id)),
                Task.Run(() => NewService().LogPlay(userId, null, _db.Believe.Id, playId: id)));

            Assert.Equal([LogPlayResult.Logged, LogPlayResult.AlreadyLogged], results.Order());
            Assert.Equal(1, await _db.Context.TrackPlays.CountAsync(p => p.Id == id));
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }
}
