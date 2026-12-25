using Microsoft.Extensions.Logging.Abstractions;
using Coral.Database.Models;
using Coral.Dto.History;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

public class HistoryServiceTests : TransactionTestBase
{
    private readonly ILibraryService _libraryService = Substitute.For<ILibraryService>();
    private readonly IPlaybackService _playbackService = Substitute.For<IPlaybackService>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public HistoryServiceTests(DatabaseFixture fixture) : base(fixture)
    {
        // Albums without embeddings get no recommendations, as in LibraryService
        _libraryService.GetRecommendationsForAlbum(Arg.Any<Guid>()).Returns(_ => new List<AlbumRecommendationDto>());
    }

    private IHistoryService HistoryService => new HistoryService(
        TestDatabase.Context,
        _libraryService,
        _playbackService,
        new MemoryCache(new MemoryCacheOptions()),
        _time,
        new AlbumMappingHelper(TestDatabase.Context),
        new FavoritedMappingHelper(TestDatabase.Context));

    private async Task<User> CreateUser(string username)
    {
        var user = new User { Username = username, PasswordHash = "not-a-real-hash" };
        TestDatabase.Context.Users.Add(user);
        await TestDatabase.Context.SaveChangesAsync();
        return user;
    }

    private async Task AddPlays(User user, Track track, params DateTime[] playedAt)
    {
        foreach (var time in playedAt)
            TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = user.Id, TrackId = track.Id, PlayedAt = time });
        await TestDatabase.Context.SaveChangesAsync();
    }

    private static SimpleAlbumDto Album(Guid id, string name) =>
        new() { Id = id, Name = name, Artists = new List<SimpleArtistDto>() };

    private static AlbumRecommendationDto Recommendation(SimpleAlbumDto album, int similarity) =>
        new() { Album = album, SimilarityPercentage = similarity };

    private void GivenSimilarAlbums(Album seed, params AlbumRecommendationDto[] recommendations) =>
        _libraryService.GetRecommendationsForAlbum(seed.Id).Returns(recommendations.ToList());

    // Logging

    [Fact]
    public async Task LogPlay_KnownTrack_StoresPlayForUserAndRaisesPlaybackEvent()
    {
        var user = await CreateUser("alice");
        var track = TestDatabase.Believe;
        var trackDto = new TrackDto { Id = track.Id, Title = track.Title };
        _libraryService.GetTrackDto(track.Id).Returns(trackDto);

        var logged = await HistoryService.LogPlay(user.Id, null, track.Id);

        Assert.Equal(LogPlayResult.Logged, logged);
        var play = Assert.Single(await TestDatabase.Context.TrackPlays.ToListAsync());
        Assert.Equal(user.Id, play.UserId);
        Assert.Equal(track.Id, play.TrackId);
        Assert.Equal(Now, play.PlayedAt);
        _playbackService.Received(1).RegisterPlayback(trackDto);
    }

    [Fact]
    public async Task LogPlay_UnknownTrack_ReturnsTrackNotFoundAndStoresNothing()
    {
        var user = await CreateUser("alice");

        var logged = await HistoryService.LogPlay(user.Id, null, Guid.NewGuid());

        Assert.Equal(LogPlayResult.TrackNotFound, logged);
        Assert.Empty(await TestDatabase.Context.TrackPlays.ToListAsync());
        _playbackService.DidNotReceiveWithAnyArgs().RegisterPlayback(default!);
    }

    [Fact]
    public async Task LogPlay_OldPlay_IsStoredWithoutRaisingPlaybackEvent()
    {
        var user = await CreateUser("alice");
        var playedAt = Now.AddHours(-3);

        var logged = await HistoryService.LogPlay(user.Id, null, TestDatabase.Believe.Id, playedAt);

        Assert.Equal(LogPlayResult.Logged, logged);
        var play = Assert.Single(await TestDatabase.Context.TrackPlays.ToListAsync());
        Assert.Equal(playedAt, play.PlayedAt);
        _playbackService.DidNotReceiveWithAnyArgs().RegisterPlayback(default!);
    }

    [Fact]
    public async Task LogPlay_TwoUsers_HistoryIsKeptPerUser()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");

        await HistoryService.LogPlay(alice.Id, null, TestDatabase.Believe.Id);
        await HistoryService.LogPlay(alice.Id, null, TestDatabase.BlankPages.Id);
        await HistoryService.LogPlay(bob.Id, null, TestDatabase.Fuwarin.Id);

        var alicePlays = await TestDatabase.Context.TrackPlays.Where(p => p.UserId == alice.Id).ToListAsync();
        var bobPlays = await TestDatabase.Context.TrackPlays.Where(p => p.UserId == bob.Id).ToListAsync();
        Assert.Equal(2, alicePlays.Count);
        Assert.Equal(TestDatabase.Fuwarin.Id, Assert.Single(bobPlays).TrackId);
    }

    // Recommendations

    [Fact]
    public async Task GetAlbumRecommendations_NoHistory_ReturnsEmpty()
    {
        var user = await CreateUser("alice");

        var result = await HistoryService.GetAlbumRecommendations(user.Id, 20);

        Assert.Empty(result);
        await _libraryService.DidNotReceiveWithAnyArgs().GetRecommendationsForAlbum(default);
    }

    [Fact]
    public async Task GetAlbumRecommendations_PlayedAlbumsWithoutEmbeddings_ReturnsEmpty()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.Believe, Now.AddHours(-1));
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle);

        var result = await HistoryService.GetAlbumRecommendations(user.Id, 20);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetAlbumRecommendations_ExcludesAlbumsTheUserHasPlayed()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.Believe, Now.AddHours(-1));
        await AddPlays(user, TestDatabase.Fuwarin, Now.AddDays(-200)); // long ago, but still played
        var unplayed = Album(Guid.NewGuid(), "Unplayed");
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle,
            Recommendation(Album(TestDatabase.Radio.Id, TestDatabase.Radio.Name), 95),
            Recommendation(unplayed, 80));

        var result = await HistoryService.GetAlbumRecommendations(user.Id, 20);

        Assert.Equal(unplayed.Id, Assert.Single(result).Album.Id);
    }

    /// <summary>The cached answer holds the artwork's address, which is gone once the cover changes.</summary>
    [Fact]
    public async Task GetAlbumRecommendations_AfterACoverChanged_AreReadAgain()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.Believe, Now.AddHours(-1));
        var similar = Album(Guid.NewGuid(), "Similar");
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle, Recommendation(similar, 80));
        var service = HistoryService;
        await service.GetAlbumRecommendations(user.Id, 20);
        var newCover = Album(similar.Id, "Similar") with { Artworks = new ArtworkDto { Small = "new" } };
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle, Recommendation(newCover, 80));

        await new ArtworkService(TestDatabase.Context, NullLogger<ArtworkService>.Instance).Show(TestDatabase.Radio.Id, null);

        Assert.Equal("new", Assert.Single(await service.GetAlbumRecommendations(user.Id, 20)).Album.Artworks!.Small);
    }

    [Fact]
    public async Task GetAlbumRecommendations_OnlyUsesTheCurrentUsersHistory()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        await AddPlays(alice, TestDatabase.Believe, Now.AddHours(-1));
        await AddPlays(bob, TestDatabase.Fuwarin, Now.AddHours(-1));
        var fromAlice = Album(Guid.NewGuid(), "Similar to Alice's plays");
        var fromBob = Album(Guid.NewGuid(), "Similar to Bob's plays");
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle,
            Recommendation(fromAlice, 80),
            Recommendation(Album(TestDatabase.Radio.Id, TestDatabase.Radio.Name), 90)); // Bob played it, Alice didn't
        GivenSimilarAlbums(TestDatabase.Radio, Recommendation(fromBob, 80));

        var result = await HistoryService.GetAlbumRecommendations(alice.Id, 20);

        Assert.Equal(new[] { TestDatabase.Radio.Id, fromAlice.Id }, result.Select(r => r.Album.Id));
        await _libraryService.DidNotReceive().GetRecommendationsForAlbum(TestDatabase.Radio.Id);
    }

    [Fact]
    public async Task GetAlbumRecommendations_RanksByRecentAndFrequentPlays()
    {
        var user = await CreateUser("alice");
        // Played a lot this week
        await AddPlays(user, TestDatabase.LilSouljah, Now.AddDays(-1), Now.AddDays(-2), Now.AddDays(-3));
        await AddPlays(user, TestDatabase.Zusterliefde, Now.AddDays(-1));
        // Played once, two months ago
        await AddPlays(user, TestDatabase.Believe, Now.AddDays(-60));

        var likeRecent = Album(Guid.NewGuid(), "Like the album played this week");
        var likeOld = Album(Guid.NewGuid(), "Like the album played months ago");
        var likeBoth = Album(Guid.NewGuid(), "Like both");
        GivenSimilarAlbums(TestDatabase.ALittleWhileLonger,
            Recommendation(likeRecent, 70),
            Recommendation(likeBoth, 60));
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle,
            Recommendation(likeOld, 95),
            Recommendation(likeBoth, 90));

        var result = await HistoryService.GetAlbumRecommendations(user.Id, 20);

        Assert.Equal(new[] { likeRecent.Id, likeBoth.Id, likeOld.Id }, result.Select(r => r.Album.Id));
        // The percentage is the closest match to any one played album
        Assert.Equal(90, result.Single(r => r.Album.Id == likeBoth.Id).SimilarityPercentage);
    }

    [Fact]
    public async Task GetAlbumRecommendations_RespectsLimit()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.Believe, Now.AddHours(-1));
        GivenSimilarAlbums(TestDatabase.BelieveBlankPagesSingle,
            Enumerable.Range(0, 10).Select(i => Recommendation(Album(Guid.NewGuid(), $"Album {i}"), 90 - i)).ToArray());

        var result = await HistoryService.GetAlbumRecommendations(user.Id, 3);

        Assert.Equal(new[] { 90, 89, 88 }, result.Select(r => r.SimilarityPercentage));
    }

    // Most played tracks by artist

    [Fact]
    public async Task GetMostPlayedTracksByArtist_RanksByPlayCountThenMostRecentPlay()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.GimmeASec, Now.AddDays(-2), Now.AddDays(-9));
        await AddPlays(user, TestDatabase.LilSouljah, Now.AddDays(-5), Now.AddDays(-6), Now.AddDays(-7));
        await AddPlays(user, TestDatabase.Zusterliefde, Now.AddDays(-1), Now.AddDays(-8));
        await AddPlays(user, TestDatabase.Believe, Now, Now, Now, Now); // another artist

        var result = await HistoryService.GetMostPlayedTracksByArtist(user.Id, TestDatabase.Lenzman.Id, 0, 5);

        Assert.NotNull(result);
        Assert.Equal(
            new[] { TestDatabase.LilSouljah.Id, TestDatabase.Zusterliefde.Id, TestDatabase.GimmeASec.Id },
            result.Data.Select(t => t.Track.Id));
        Assert.Equal(new[] { 3, 2, 2 }, result.Data.Select(t => t.PlayCount));
        Assert.Equal(Now.AddDays(-5), result.Data[0].LastPlayedAt);
        Assert.Equal(TestDatabase.ALittleWhileLonger.Name, result.Data[0].Track.Album.Name);
        Assert.Equal(3, result.TotalRecords);
        Assert.Equal(0, result.AvailableRecords);
    }

    [Fact]
    public async Task GetMostPlayedTracksByArtist_OnlyCountsTheCurrentUsersPlays()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        await AddPlays(alice, TestDatabase.Yasukuni, Now.AddDays(-1));
        await AddPlays(bob, TestDatabase.Yasukuni, Now.AddDays(-1), Now.AddDays(-2));
        await AddPlays(bob, TestDatabase.Combo, Now.AddDays(-1));

        var aliceResult = await HistoryService.GetMostPlayedTracksByArtist(alice.Id, TestDatabase.Lenzman.Id, 0, 5);
        var aliceTatora = await HistoryService.GetMostPlayedTracksByArtist(alice.Id, TestDatabase.Tatora.Id, 0, 5);

        Assert.NotNull(aliceResult);
        var played = Assert.Single(aliceResult.Data);
        Assert.Equal(TestDatabase.Yasukuni.Id, played.Track.Id);
        Assert.Equal(1, played.PlayCount);
        // Not played the artist at all: an empty page
        Assert.NotNull(aliceTatora);
        Assert.Empty(aliceTatora.Data);
        Assert.Equal(0, aliceTatora.TotalRecords);
    }

    [Fact]
    public async Task GetMostPlayedTracksByArtist_IncludesTracksWhereTheArtistIsAGuestOrRemixer()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.LilSouljah, Now.AddDays(-1)); // Slay as guest
        await AddPlays(user, TestDatabase.DownForWhatever, Now.AddDays(-1)); // Jubei as remixer
        await AddPlays(user, TestDatabase.Zusterliefde, Now.AddDays(-1)); // neither

        var slay = await HistoryService.GetMostPlayedTracksByArtist(user.Id, TestDatabase.Slay.Id, 0, 5);
        var jubei = await HistoryService.GetMostPlayedTracksByArtist(user.Id, TestDatabase.Jubei.Id, 0, 5);

        Assert.Equal(TestDatabase.LilSouljah.Id, Assert.Single(slay!.Data).Track.Id);
        Assert.Equal(TestDatabase.DownForWhatever.Id, Assert.Single(jubei!.Data).Track.Id);
    }

    [Fact]
    public async Task GetMostPlayedTracksByArtist_PagesAndReportsWhetherMoreRemain()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.LilSouljah, Now.AddDays(-1), Now.AddDays(-1), Now.AddDays(-1), Now.AddDays(-1));
        await AddPlays(user, TestDatabase.Zusterliefde, Now.AddDays(-1), Now.AddDays(-1), Now.AddDays(-1));
        await AddPlays(user, TestDatabase.GimmeASec, Now.AddDays(-1), Now.AddDays(-1));
        await AddPlays(user, TestDatabase.Starlight, Now.AddDays(-1));

        var first = await HistoryService.GetMostPlayedTracksByArtist(user.Id, TestDatabase.Lenzman.Id, 0, 2);
        var second = await HistoryService.GetMostPlayedTracksByArtist(user.Id, TestDatabase.Lenzman.Id, 2, 2);

        Assert.Equal(new[] { TestDatabase.LilSouljah.Id, TestDatabase.Zusterliefde.Id }, first!.Data.Select(t => t.Track.Id));
        Assert.Equal(4, first.TotalRecords);
        Assert.Equal(2, first.ResultCount);
        Assert.Equal(2, first.AvailableRecords);
        Assert.Equal(new[] { TestDatabase.GimmeASec.Id, TestDatabase.Starlight.Id }, second!.Data.Select(t => t.Track.Id));
        Assert.Equal(0, second.AvailableRecords);
    }

    [Fact]
    public async Task GetMostPlayedTracksByArtist_UnknownArtist_ReturnsNull()
    {
        var user = await CreateUser("alice");
        await AddPlays(user, TestDatabase.LilSouljah, Now.AddDays(-1));

        var result = await HistoryService.GetMostPlayedTracksByArtist(user.Id, Guid.NewGuid(), 0, 5);

        Assert.Null(result);
    }

    // Recently played

    private async Task<Playlist> CreatePlaylist(User? owner, string name, params Track[] tracks)
    {
        var playlist = new Playlist
        {
            Name = name,
            Description = "",
            UserId = owner?.Id,
            Tracks = tracks.Select((t, i) => new PlaylistTrack { TrackId = t.Id, Position = i }).ToList(),
        };
        TestDatabase.Context.Playlists.Add(playlist);
        await TestDatabase.Context.SaveChangesAsync();
        return playlist;
    }

    [Fact]
    public async Task RecentlyPlayed_OneEntryPerAlbumOrPlaylist_NewestPlayFirst()
    {
        var user = await CreateUser("alice");
        var mix = await CreatePlaylist(user, "Mix", TestDatabase.LilSouljah);
        // Album A: two plays, the newest wins
        await HistoryService.LogPlay(user.Id, null, TestDatabase.Believe.Id, Now.AddHours(-5));
        await HistoryService.LogPlay(user.Id, null, TestDatabase.BlankPages.Id, Now.AddHours(-1));
        // A track of album B played from the playlist counts for the playlist, not the album
        await HistoryService.LogPlay(user.Id, null, TestDatabase.LilSouljah.Id, Now.AddHours(-3), mix.Id);
        // ...and played on its own counts for the album
        await HistoryService.LogPlay(user.Id, null, TestDatabase.Zusterliefde.Id, Now.AddHours(-30));

        var recent = await HistoryService.GetRecentlyPlayed(user.Id, 50);

        Assert.Equal(
            [
                (RecentlyPlayedKind.Album, TestDatabase.BelieveBlankPagesSingle.Id, Now.AddHours(-1)),
                (RecentlyPlayedKind.Playlist, mix.Id, Now.AddHours(-3)),
                (RecentlyPlayedKind.Album, TestDatabase.ALittleWhileLonger.Id, Now.AddHours(-30)),
            ],
            recent.Select(r => (r.Kind, r.Id, r.LastPlayedAt)));
        Assert.Equal("Playlist", recent[1].Subtitle);
        Assert.Equal("Mix", recent[1].Name);
        Assert.Equal(TestDatabase.BelieveBlankPagesSingle.Name, recent[0].Name);
        // Main artists only: Lenzman, not the album's guests and remixer
        Assert.Equal("Lenzman", recent[2].Subtitle);
    }

    [Fact]
    public async Task RecentlyPlayed_OnlyTheUsersOwnPlays_AndRespectsLimit()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        await AddPlays(alice, TestDatabase.Believe, Now.AddHours(-2));
        await AddPlays(alice, TestDatabase.LilSouljah, Now.AddHours(-1));
        await AddPlays(bob, TestDatabase.Fuwarin, Now);

        var recent = await HistoryService.GetRecentlyPlayed(alice.Id, 1);

        Assert.Equal([TestDatabase.ALittleWhileLonger.Id], recent.Select(r => r.Id));
        Assert.Empty(await HistoryService.GetRecentlyPlayed((await CreateUser("carol")).Id, 50));
    }

    [Fact]
    public async Task LogPlay_AnotherUsersPlaylist_IsStoredAsAnAlbumPlay()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        var bobsMix = await CreatePlaylist(bob, "Bob's mix", TestDatabase.Believe);
        var likedSongs = await CreatePlaylist(null, "Liked Songs", TestDatabase.LilSouljah);

        Assert.Equal(LogPlayResult.Logged, await HistoryService.LogPlay(alice.Id, null, TestDatabase.Believe.Id, Now.AddHours(-1), bobsMix.Id));
        Assert.Equal(LogPlayResult.Logged, await HistoryService.LogPlay(alice.Id, null, TestDatabase.LilSouljah.Id, Now, likedSongs.Id));

        var recent = await HistoryService.GetRecentlyPlayed(alice.Id, 50);
        Assert.Equal(
            [(RecentlyPlayedKind.Playlist, likedSongs.Id), (RecentlyPlayedKind.Album, TestDatabase.BelieveBlankPagesSingle.Id)],
            recent.Select(r => (r.Kind, r.Id)));
    }

    [Fact]
    public async Task RecentlyPlayed_DeletedPlaylist_ItsPlaysAreForgotten()
    {
        var user = await CreateUser("alice");
        var mix = await CreatePlaylist(user, "Mix", TestDatabase.Believe);
        await HistoryService.LogPlay(user.Id, null, TestDatabase.Believe.Id, Now, mix.Id);

        TestDatabase.Context.Playlists.Remove(mix);
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        var recent = await HistoryService.GetRecentlyPlayed(user.Id, 50);
        // SetNull turns them into plain plays of the album
        Assert.Equal([(RecentlyPlayedKind.Album, TestDatabase.BelieveBlankPagesSingle.Id)], recent.Select(r => (r.Kind, r.Id)));
    }

    // Most played albums

    [Fact]
    public async Task MostPlayedAlbums_SumsPlaysPerAlbum_TiesByLatestPlay_OnlyTheUsers()
    {
        var alice = await CreateUser("alice");
        var bob = await CreateUser("bob");
        // A Little While Longer: 3 plays over two tracks
        await AddPlays(alice, TestDatabase.LilSouljah, Now.AddDays(-3), Now.AddDays(-2));
        await AddPlays(alice, TestDatabase.Zusterliefde, Now.AddDays(-5));
        // Believe / Blank Pages: 2 plays, the newest of the two-play albums
        await AddPlays(alice, TestDatabase.Believe, Now.AddDays(-4), Now.AddHours(-1));
        // Fuwarin's album: 2 plays, older
        await AddPlays(alice, TestDatabase.Fuwarin, Now.AddDays(-6), Now.AddDays(-5));
        // Bob's plays don't count for Alice
        await AddPlays(bob, TestDatabase.Fuwarin, Now, Now, Now, Now);

        var albums = await HistoryService.GetMostPlayedAlbums(alice.Id, 20);

        Assert.Equal(
            [TestDatabase.ALittleWhileLonger.Id, TestDatabase.BelieveBlankPagesSingle.Id, TestDatabase.Fuwarin.AlbumId],
            albums.Select(a => a.Id));
        Assert.Equal([TestDatabase.ALittleWhileLonger.Id], (await HistoryService.GetMostPlayedAlbums(alice.Id, 1)).Select(a => a.Id));
        Assert.Empty(await HistoryService.GetMostPlayedAlbums((await CreateUser("carol")).Id, 20));
    }
}
