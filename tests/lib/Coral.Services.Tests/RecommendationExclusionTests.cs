using Coral.Services.Tests.Helpers;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The user (QA): users want to exclude a track from recommendations, and manage the excluded tracks in Settings.
/// Each user has their own list, and an excluded track never shows up in their recommendations.
/// </summary>
public class RecommendationExclusionTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private readonly IEmbeddingService _embeddings = Substitute.For<IEmbeddingService>();

    private RecommendationExclusionService Exclusions() =>
        new(TestDatabase.Context, new FavoritedMappingHelper(TestDatabase.Context));

    private LibraryService Library() => new(TestDatabase.Context, new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(), _embeddings,
        new ArtworkMappingHelper(TestDatabase.Context), new FavoritedMappingHelper(TestDatabase.Context));

    private void SwitchTo(Guid userId)
    {
        TestDatabase.Context.CurrentUserId = userId;
        TestDatabase.Context.ChangeTracker.Clear();
    }

    /// <summary>Believe's neighbours: LilSouljah, GimmeASec, Zusterliefde (none on Believe's single).</summary>
    private void SimilarToBelieve()
    {
        var db = TestDatabase;
        _embeddings.SimilarTo(db.Believe.Id,
            new List<(Guid, double)>
            {
                (db.Believe.Id, 0.0),
                (db.LilSouljah.Id, 0.01),
                (db.GimmeASec.Id, 0.02),
                (db.Zusterliefde.Id, 0.03),
            });
    }

    [Fact]
    public async Task Add_List_Remove_NewestFirst()
    {
        var db = TestDatabase;
        db.SignIn();

        Assert.Equal(ExclusionResult.Done, await Exclusions().Add(db.LilSouljah.Id));
        await Task.Delay(10);
        Assert.Equal(ExclusionResult.Done, await Exclusions().Add(db.Zusterliefde.Id));

        var list = await Exclusions().List();
        Assert.Equal([db.Zusterliefde.Id, db.LilSouljah.Id], list.Select(e => e.Track.Id));
        Assert.All(list, e => Assert.NotNull(e.Track.Album));

        Assert.Equal(ExclusionResult.Done, await Exclusions().Remove(db.Zusterliefde.Id));
        Assert.Equal([db.LilSouljah.Id], (await Exclusions().List()).Select(e => e.Track.Id));
    }

    [Fact]
    public async Task Add_Twice_KeepsOneRow()
    {
        var db = TestDatabase;
        db.SignIn();

        Assert.Equal(ExclusionResult.Done, await Exclusions().Add(db.LilSouljah.Id));
        Assert.Equal(ExclusionResult.Done, await Exclusions().Add(db.LilSouljah.Id));

        Assert.Single(await Exclusions().List());
    }

    [Fact]
    public async Task UnknownTrack_And_TrackNotExcluded_AreNotFound()
    {
        var db = TestDatabase;
        db.SignIn();

        Assert.Equal(ExclusionResult.NotFound, await Exclusions().Add(Guid.NewGuid()));
        Assert.Equal(ExclusionResult.NotFound, await Exclusions().Remove(db.LilSouljah.Id));
        Assert.Empty(await Exclusions().List());
    }

    [Fact]
    public async Task Lists_ArePerUser()
    {
        var db = TestDatabase;
        var bob = db.SignIn("bob");
        var alice = db.SignIn("alice");
        SimilarToBelieve();

        SwitchTo(bob);
        await Exclusions().Add(db.LilSouljah.Id);

        SwitchTo(alice);
        Assert.Empty(await Exclusions().List());
        Assert.Contains(db.LilSouljah.Id, (await Library().GetRecommendationsForTrack(db.Believe.Id)).Select(t => t.Id));
        Assert.Equal(ExclusionResult.NotFound, await Exclusions().Remove(db.LilSouljah.Id));

        SwitchTo(bob);
        Assert.Single(await Exclusions().List());
        Assert.DoesNotContain(db.LilSouljah.Id, (await Library().GetRecommendationsForTrack(db.Believe.Id)).Select(t => t.Id));
    }

    [Fact]
    public async Task DeletingTheTrackOrTheUser_DeletesTheExclusion()
    {
        var db = TestDatabase;
        var userId = db.SignIn();
        await Exclusions().Add(db.LilSouljah.Id);
        await Exclusions().Add(db.Zusterliefde.Id);

        await db.Context.Database.ExecuteSqlAsync($"DELETE FROM Tracks WHERE Id = {db.Zusterliefde.Id}");
        Assert.Equal(1, await db.Context.ExcludedTracks.IgnoreQueryFilters().CountAsync());

        await db.Context.Users.Where(u => u.Id == userId).ExecuteDeleteAsync();
        Assert.Equal(0, await db.Context.ExcludedTracks.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task GetRecommendationsForTrack_LeavesOutExcludedTracks()
    {
        var db = TestDatabase;
        db.SignIn();
        SimilarToBelieve();
        await Exclusions().Add(db.GimmeASec.Id);

        var recommendations = await Library().GetRecommendationsForTrack(db.Believe.Id);

        Assert.Equal([db.LilSouljah.Id, db.Zusterliefde.Id], recommendations.Select(t => t.Id));
    }

    [Fact]
    public async Task GetRecommendationsForTrack_StillWorks_WhenTheSeedIsExcluded()
    {
        var db = TestDatabase;
        db.SignIn();
        SimilarToBelieve();
        await Exclusions().Add(db.Believe.Id);

        var recommendations = await Library().GetRecommendationsForTrack(db.Believe.Id);

        Assert.Equal([db.LilSouljah.Id, db.GimmeASec.Id, db.Zusterliefde.Id], recommendations.Select(t => t.Id));
    }

    [Fact]
    public async Task PlaylistRecommendations_LeaveOutExcludedTracks()
    {
        var db = TestDatabase;
        var userId = db.SignIn();
        SimilarToBelieve();
        // One track: no spread step
        _embeddings.GetEmbeddingsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(new Dictionary<Guid, float[]>());
        var playlists = new UserPlaylistService(db.Context, Library(), new FavoritedMappingHelper(db.Context), new PlaylistRecommender(Library(), _embeddings));
        var playlist = await playlists.CreatePlaylist(userId, new CreatePlaylistRequest("Mix", null, [db.Believe.Id]));
        await Exclusions().Add(db.LilSouljah.Id);

        var recommendations = await playlists.GetRecommendations(userId, playlist.Playlist!.Id);

        // GimmeASec and Zusterliefde share an album: the list takes one of them
        var id = Assert.Single(recommendations!).Id;
        Assert.Contains(id, new[] { db.GimmeASec.Id, db.Zusterliefde.Id });
    }
}
