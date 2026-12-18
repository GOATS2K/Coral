using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.Services.Tests.Helpers;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The user (task 318): Like or Dislike a recommended track, for the seed it was recommended from. One rating per
/// track and seed; rating again replaces it, clearing removes it. Separate from hiding a track.
/// </summary>
public class TrackRatingTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private TrackRatingService Ratings() => new(TestDatabase.Context, new FavoritedMappingHelper(TestDatabase.Context));

    private RecommendationExclusionService Exclusions() =>
        new(TestDatabase.Context, new FavoritedMappingHelper(TestDatabase.Context));

    private void SwitchTo(Guid userId)
    {
        TestDatabase.Context.CurrentUserId = userId;
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private static SetTrackRatingDto ForSeed(Guid seed, TrackRatingValue rating = TrackRatingValue.Up,
        TrackRatingSource source = TrackRatingSource.MoreLikeThis) =>
        new() { Rating = rating, Source = source, SeedTrackId = seed };

    private async Task<Guid> Playlist(Guid userId, string name = "Mix")
    {
        var playlist = new Playlist
        {
            Id = Guid.NewGuid(), Name = name, Description = "", UserId = userId,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        TestDatabase.Context.Playlists.Add(playlist);
        await TestDatabase.Context.SaveChangesAsync();
        return playlist.Id;
    }

    [Fact]
    public async Task Set_ReturnsTheRating_WithTrackAndSeed()
    {
        var db = TestDatabase;
        db.SignIn();

        var result = await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id, source: TrackRatingSource.Autoplay));

        Assert.Equal(TrackRatingOutcome.Done, result.Outcome);
        var rating = result.Rating!;
        Assert.Equal(db.LilSouljah.Id, rating.Track.Id);
        Assert.Equal(db.Believe.Id, rating.SeedTrack!.Id);
        Assert.Null(rating.Playlist);
        Assert.Equal(TrackRatingValue.Up, rating.Rating);
        Assert.Equal(TrackRatingSource.Autoplay, rating.Source);
    }

    [Fact]
    public async Task RatingAgain_ReplacesTheOldRating()
    {
        var db = TestDatabase;
        db.SignIn();

        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id));
        var first = (await Ratings().List()).Single().RatedAt;
        await Task.Delay(10);
        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id, TrackRatingValue.Down, TrackRatingSource.Radio));

        var rating = Assert.Single(await Ratings().List());
        Assert.Equal(TrackRatingValue.Down, rating.Rating);
        Assert.Equal(TrackRatingSource.Radio, rating.Source);
        Assert.True(rating.RatedAt > first);
    }

    [Fact]
    public async Task Clear_RemovesOnlyThatSeedsRating()
    {
        var db = TestDatabase;
        db.SignIn();

        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id));
        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.GimmeASec.Id, TrackRatingValue.Down));
        Assert.Equal(2, (await Ratings().List()).Count);

        Assert.Equal(RatingClearResult.Done, await Ratings().Clear(db.LilSouljah.Id, db.Believe.Id, null));

        var left = Assert.Single(await Ratings().List());
        Assert.Equal(db.GimmeASec.Id, left.SeedTrack!.Id);
        Assert.Equal(RatingClearResult.NotFound, await Ratings().Clear(db.LilSouljah.Id, db.Believe.Id, null));
    }

    [Fact]
    public async Task List_IsNewestFirst_AndFiltersBySeed()
    {
        var db = TestDatabase;
        db.SignIn();

        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id));
        await Task.Delay(10);
        await Ratings().Set(db.Zusterliefde.Id, ForSeed(db.GimmeASec.Id));
        await Task.Delay(10);
        await Ratings().Set(db.GimmeASec.Id, ForSeed(db.Believe.Id, TrackRatingValue.Down));

        Assert.Equal([db.GimmeASec.Id, db.Zusterliefde.Id, db.LilSouljah.Id], (await Ratings().List()).Select(r => r.Track.Id));
        Assert.Equal([db.GimmeASec.Id, db.LilSouljah.Id], (await Ratings().List(db.Believe.Id)).Select(r => r.Track.Id));
    }

    [Fact]
    public async Task PlaylistRatings_NameThePlaylist_AndAreTheirOwnContext()
    {
        var db = TestDatabase;
        var user = db.SignIn();
        var playlist = await Playlist(user, "Rollin");

        var set = await Ratings().Set(db.LilSouljah.Id, new SetTrackRatingDto
        {
            Rating = TrackRatingValue.Up, Source = TrackRatingSource.PlaylistRecommendations, PlaylistId = playlist,
        });
        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id, TrackRatingValue.Down));

        Assert.Equal(TrackRatingOutcome.Done, set.Outcome);
        var rating = Assert.Single(await Ratings().List(playlistId: playlist));
        Assert.Equal(new RatingPlaylistDto(playlist, "Rollin"), rating.Playlist);
        Assert.Null(rating.SeedTrack);
        Assert.Equal(2, (await Ratings().List()).Count);
        Assert.Equal(RatingClearResult.Done, await Ratings().Clear(db.LilSouljah.Id, null, playlist));
        Assert.Single(await Ratings().List());
    }

    [Fact]
    public async Task UnknownTrackSeedOrPlaylist_AreNotFound_AndContextMustBeOne()
    {
        var db = TestDatabase;
        var user = db.SignIn();
        var playlist = await Playlist(user);
        var other = db.SignIn("other");
        var theirs = await Playlist(other);
        SwitchTo(user);

        Assert.Equal(TrackRatingOutcome.TrackNotFound, (await Ratings().Set(Guid.NewGuid(), ForSeed(db.Believe.Id))).Outcome);
        Assert.Equal(TrackRatingOutcome.SeedTrackNotFound, (await Ratings().Set(db.LilSouljah.Id, ForSeed(Guid.NewGuid()))).Outcome);
        Assert.Equal(TrackRatingOutcome.PlaylistNotFound, (await Ratings().Set(db.LilSouljah.Id, new SetTrackRatingDto { PlaylistId = theirs })).Outcome);
        Assert.Equal(TrackRatingOutcome.BadContext, (await Ratings().Set(db.LilSouljah.Id, new SetTrackRatingDto())).Outcome);
        Assert.Equal(TrackRatingOutcome.BadContext,
            (await Ratings().Set(db.LilSouljah.Id, new SetTrackRatingDto { SeedTrackId = db.Believe.Id, PlaylistId = playlist })).Outcome);
        Assert.Equal(RatingClearResult.BadContext, await Ratings().Clear(db.LilSouljah.Id, null, null));
        Assert.Empty(await Ratings().List());
    }

    [Fact]
    public async Task Ratings_ArePerUser()
    {
        var db = TestDatabase;
        var bob = db.SignIn("bob");
        var alice = db.SignIn("alice");

        SwitchTo(bob);
        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id));

        SwitchTo(alice);
        Assert.Empty(await Ratings().List());
        Assert.Equal(RatingClearResult.NotFound, await Ratings().Clear(db.LilSouljah.Id, db.Believe.Id, null));
        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id, TrackRatingValue.Down));

        SwitchTo(bob);
        Assert.Equal(TrackRatingValue.Up, Assert.Single(await Ratings().List()).Rating);
    }

    [Fact]
    public async Task Dislike_IsNotHide_AndHideLeavesRatings()
    {
        var db = TestDatabase;
        db.SignIn();

        await Ratings().Set(db.LilSouljah.Id, ForSeed(db.Believe.Id, TrackRatingValue.Down));
        Assert.Empty(await Exclusions().List());

        await Exclusions().Add(db.LilSouljah.Id);
        await Exclusions().Remove(db.LilSouljah.Id);
        Assert.Single(await Ratings().List());
    }

    [Fact]
    public async Task DeletingTheSeedPlaylist_RemovesItsRatings()
    {
        var db = TestDatabase;
        var user = db.SignIn();
        var playlist = await Playlist(user);
        await Ratings().Set(db.LilSouljah.Id, new SetTrackRatingDto { PlaylistId = playlist, Source = TrackRatingSource.PlaylistRecommendations });

        await db.Context.Playlists.Where(p => p.Id == playlist).ExecuteDeleteAsync();

        Assert.Empty(await Ratings().List());
    }
}
