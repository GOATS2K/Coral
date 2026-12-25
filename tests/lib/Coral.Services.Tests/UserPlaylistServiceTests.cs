using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

public class UserPlaylistServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly ILibraryService _libraryService = Substitute.For<ILibraryService>();
    private readonly IEmbeddingService _embeddings = Substitute.For<IEmbeddingService>();

    private IUserPlaylistService Service => new UserPlaylistService(
        TestDatabase.Context,
        _libraryService,
        Substitute.For<IFavoritedMappingHelper>(),
        new PlaylistRecommender(_libraryService, _embeddings));

    private async Task<Guid> CreateUser(string name)
    {
        var user = new User { Id = Guid.NewGuid(), Username = name, PasswordHash = "x" };
        TestDatabase.Context.Users.Add(user);
        await TestDatabase.Context.SaveChangesAsync();
        return user.Id;
    }

    private async Task<PlaylistDto> Create(Guid userId, string name, params Track[] tracks)
    {
        var result = await Service.CreatePlaylist(userId,
            new CreatePlaylistRequest(name, null, tracks.Select(t => t.Id).ToList()));
        Assert.Equal(PlaylistOutcome.Done, result.Outcome);
        return result.Playlist!;
    }

    private static List<Guid> TrackIds(PlaylistDto playlist) => playlist.Tracks.Select(t => t.Track.Id).ToList();

    private static void AssertContiguous(PlaylistDto playlist) =>
        Assert.Equal(Enumerable.Range(0, playlist.Tracks.Count), playlist.Tracks.Select(t => t.Position));

    [Fact]
    public async Task CreatePlaylist_WithTracks_KeepsTheirOrder_AndSummarises()
    {
        var userId = await CreateUser("owner");
        var db = TestDatabase;

        var playlist = await Create(userId, " Road trip ", db.LilSouljah, db.Believe);

        Assert.Equal("Road trip", playlist.Name);
        Assert.Equal([db.LilSouljah.Id, db.Believe.Id], TrackIds(playlist));
        AssertContiguous(playlist);
        Assert.Equal(2, playlist.TrackCount);
        Assert.Equal(db.LilSouljah.DurationInSeconds + db.Believe.DurationInSeconds, playlist.DurationInSeconds);
    }

    [Fact]
    public async Task Playlists_AreOnlyVisibleToTheirOwner()
    {
        var owner = await CreateUser("owner");
        var other = await CreateUser("other");
        var playlist = await Create(owner, "Mine", TestDatabase.Believe);

        Assert.Single(await Service.GetPlaylists(owner));
        Assert.Empty(await Service.GetPlaylists(other));
        Assert.Null(await Service.GetPlaylist(other, playlist.Id));
        Assert.Equal(PlaylistOutcome.NotFound,
            (await Service.AddTracks(other, playlist.Id, new AddPlaylistTracksRequest([TestDatabase.Believe.Id]))).Outcome);
        Assert.Equal(PlaylistOutcome.NotFound,
            (await Service.UpdatePlaylist(other, playlist.Id, new UpdatePlaylistRequest("Stolen"))).Outcome);
        Assert.False(await Service.DeletePlaylist(other, playlist.Id));
        Assert.NotNull(await Service.GetPlaylist(owner, playlist.Id));
    }

    [Fact]
    public async Task AddTracks_AtAPosition_InsertsInOrder_AndAllowsDuplicates()
    {
        var userId = await CreateUser("owner");
        var db = TestDatabase;
        var playlist = await Create(userId, "Mix", db.Believe, db.BlankPages);

        var result = await Service.AddTracks(userId, playlist.Id,
            new AddPlaylistTracksRequest([db.LilSouljah.Id, db.Believe.Id], Position: 1));
        var appended = await Service.AddTracks(userId, playlist.Id, new AddPlaylistTracksRequest([db.Zusterliefde.Id]));

        Assert.Equal(PlaylistOutcome.Done, result.Outcome);
        Assert.Equal(
            [db.Believe.Id, db.LilSouljah.Id, db.Believe.Id, db.BlankPages.Id, db.Zusterliefde.Id],
            TrackIds(appended.Playlist!));
        AssertContiguous(appended.Playlist!);
    }

    [Fact]
    public async Task RemoveTrack_RemovesThatEntryOnly_AndCloseTheGap()
    {
        var userId = await CreateUser("owner");
        var db = TestDatabase;
        var playlist = await Create(userId, "Mix", db.Believe, db.LilSouljah, db.Believe);
        var secondBelieve = playlist.Tracks[2].Id;

        var result = await Service.RemoveTrack(userId, playlist.Id, secondBelieve);

        Assert.Equal([db.Believe.Id, db.LilSouljah.Id], TrackIds(result.Playlist!));
        Assert.Equal(playlist.Tracks[0].Id, result.Playlist!.Tracks[0].Id);
        AssertContiguous(result.Playlist!);
        Assert.Equal(PlaylistOutcome.NotFound, (await Service.RemoveTrack(userId, playlist.Id, secondBelieve)).Outcome);
    }

    [Fact]
    public async Task MoveTrack_UpAndDown()
    {
        var userId = await CreateUser("owner");
        var db = TestDatabase;
        var playlist = await Create(userId, "Mix", db.Believe, db.BlankPages, db.LilSouljah, db.Zusterliefde);

        var down = await Service.MoveTrack(userId, playlist.Id, playlist.Tracks[0].Id, 2);
        Assert.Equal([db.BlankPages.Id, db.LilSouljah.Id, db.Believe.Id, db.Zusterliefde.Id], TrackIds(down.Playlist!));
        AssertContiguous(down.Playlist!);

        var up = await Service.MoveTrack(userId, playlist.Id, playlist.Tracks[3].Id, 0);
        Assert.Equal([db.Zusterliefde.Id, db.BlankPages.Id, db.LilSouljah.Id, db.Believe.Id], TrackIds(up.Playlist!));
        AssertContiguous(up.Playlist!);
    }

    [Fact]
    public async Task BadRequests_AreRefused()
    {
        var userId = await CreateUser("owner");
        var playlist = await Create(userId, "Mix", TestDatabase.Believe);

        Assert.Equal(PlaylistOutcome.BadName, (await Service.CreatePlaylist(userId, new CreatePlaylistRequest("  "))).Outcome);
        Assert.Equal(PlaylistOutcome.UnknownTracks,
            (await Service.CreatePlaylist(userId, new CreatePlaylistRequest("X", null, [Guid.NewGuid()]))).Outcome);
        Assert.Equal(PlaylistOutcome.BadPosition,
            (await Service.AddTracks(userId, playlist.Id, new AddPlaylistTracksRequest([TestDatabase.Believe.Id], 5))).Outcome);
        Assert.Equal(PlaylistOutcome.BadPosition,
            (await Service.MoveTrack(userId, playlist.Id, playlist.Tracks[0].Id, 1)).Outcome);
        Assert.Equal(PlaylistOutcome.BadName,
            (await Service.UpdatePlaylist(userId, playlist.Id, new UpdatePlaylistRequest(""))).Outcome);
    }

    [Fact]
    public async Task GetPlaylists_MostRecentlyChangedFirst()
    {
        var userId = await CreateUser("owner");
        var older = await Create(userId, "Older");
        await Task.Delay(20);
        await Create(userId, "Newer");
        await Task.Delay(20);

        await Service.UpdatePlaylist(userId, older.Id, new UpdatePlaylistRequest(Description: "edited"));

        Assert.Equal(["Older", "Newer"], (await Service.GetPlaylists(userId)).Select(p => p.Name));
    }

    [Fact]
    public async Task GetRecommendations_LeavesOutWhatsInThePlaylist()
    {
        var userId = await CreateUser("owner");
        var db = TestDatabase;
        var playlist = await Create(userId, "Mix", db.Believe, db.LilSouljah);
        Track[] tracks = [db.Believe, db.LilSouljah, db.Zusterliefde, db.GimmeASec];

        _libraryService.GetRecommendationPools(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new Dictionary<Guid, List<Guid>>
        {
            [db.Believe.Id] = [db.Zusterliefde.Id, db.LilSouljah.Id, db.GimmeASec.Id],
            [db.LilSouljah.Id] = [db.GimmeASec.Id, db.Believe.Id],
        });
        _libraryService.GetMoodFeatures(Arg.Any<IEnumerable<Guid>>())
            .Returns(call => tracks.Where(t => call.Arg<IEnumerable<Guid>>().Contains(t.Id)).ToDictionary(
                t => t.Id,
                // Each on its own album: the list takes one track per album
                t => new MoodFeatureTrack(t.Id, Guid.NewGuid(), t.Title, [Guid.NewGuid()],
                    new MoodFeatures(null, null, null, null, null, null, null))));
        _libraryService.GetFeatureSpread().Returns(FeatureSpread.Unit);
        // No embeddings: no spread step
        _embeddings.GetEmbeddingsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new Dictionary<Guid, float[]>());
        _libraryService.GetTracksById(Arg.Any<IEnumerable<Guid>>())
            .Returns(call => call.Arg<IEnumerable<Guid>>().Distinct().ToDictionary(id => id, id => new SimpleTrackDto
            {
                Id = id,
                Title = tracks.First(t => t.Id == id).Title,
                Artists = [],
                Album = new SimpleTrackAlbumDto { Id = Guid.NewGuid(), Name = "" },
            }));

        var recommendations = await Service.GetRecommendations(userId, playlist.Id, seed: 1);

        // Nothing already in the playlist comes back; the same seed gives the same list
        Assert.Equal(new[] { db.GimmeASec.Id, db.Zusterliefde.Id }.ToHashSet(),
            recommendations!.Select(t => t.Id).ToHashSet());
        Assert.Equal(recommendations.Select(t => t.Id),
            (await Service.GetRecommendations(userId, playlist.Id, seed: 1))!.Select(t => t.Id));
        Assert.Null(await Service.GetRecommendations(await CreateUser("other"), playlist.Id));
    }

    [Fact]
    public async Task ATrackThatIsGone_KeepsItsPlace_AndItsRowCanMoveAndGo()
    {
        var userId = await CreateUser("owner");
        var db = TestDatabase;
        var playlist = await Create(userId, "Late night", db.LilSouljah, db.Believe, db.Starlight);
        db.Context.RememberedTracks.Add(new RememberedTrack
        {
            Id = db.Believe.Id, FilePath = "/usb/believe.flac", Title = "Believe", Artist = "Tatora", DurationInSeconds = 200, Analysis = "{}", Plays = "[]", HiddenBy = "[]",
        });
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();
        await db.Context.Tracks.Where(t => t.Id == db.Believe.Id).ExecuteDeleteAsync();

        // Tracks and its counts are only what can play, as an app that doesn't know Gone needs
        var now = (await Service.GetPlaylist(userId, playlist.Id))!;
        Assert.Equal([db.LilSouljah.Id, db.Starlight.Id], TrackIds(now));
        Assert.Equal([0, 2], now.Tracks.Select(t => t.Position));
        Assert.Equal((2, db.LilSouljah.DurationInSeconds + db.Starlight.DurationInSeconds), (now.TrackCount, now.DurationInSeconds));
        Assert.Equal(2, (await Service.GetPlaylists(userId)).Single().TrackCount);
        var gone = Assert.Single(now.Gone);
        Assert.Equal((db.Believe.Id, 1, "Believe", "Tatora", 200), (gone.TrackId, gone.Position, gone.Title, gone.Artist, gone.DurationInSeconds));

        now = (await Service.MoveTrack(userId, playlist.Id, gone.Id, 0)).Playlist!;
        Assert.Equal((0, 1, 2), (now.Gone.Single().Position, now.Tracks[0].Position, now.Tracks[1].Position));
        now = (await Service.AddTracks(userId, playlist.Id, new AddPlaylistTracksRequest([db.Zusterliefde.Id]))).Playlist!;
        Assert.Equal(3, now.Tracks.Last().Position);
        now = (await Service.RemoveTrack(userId, playlist.Id, gone.Id)).Playlist!;
        Assert.Empty(now.Gone);
        AssertContiguous(now);
    }
}
