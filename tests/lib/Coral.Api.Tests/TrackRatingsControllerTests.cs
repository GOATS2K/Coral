using Coral.Api.Controllers;
using Coral.Database.Models;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>GET/PUT/DELETE api/recommendations/ratings: status codes and ApiError bodies.</summary>
public class TrackRatingsControllerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private TrackRatingsController Controller() => new(
        new TrackRatingService(TestDatabase.Context, new FavoritedMappingHelper(TestDatabase.Context)));

    private SetTrackRatingDto Like() => new() { Rating = TrackRatingValue.Up, Source = TrackRatingSource.MoreLikeThis, SeedTrackId = TestDatabase.Believe.Id };

    [Fact]
    public async Task Put_ThenGet_ThenDelete()
    {
        var db = TestDatabase;
        db.SignIn();

        var put = Assert.IsType<OkObjectResult>((await Controller().RateTrack(db.LilSouljah.Id, Like())).Result);
        Assert.Equal(db.LilSouljah.Id, Assert.IsType<TrackRatingDto>(put.Value).Track.Id);

        var get = Assert.IsType<OkObjectResult>((await Controller().TrackRatings(db.Believe.Id, null)).Result);
        Assert.Equal([db.LilSouljah.Id], Assert.IsType<List<TrackRatingDto>>(get.Value).Select(r => r.Track.Id));

        Assert.IsType<OkResult>(await Controller().ClearTrackRating(db.LilSouljah.Id, db.Believe.Id, null));
        var empty = Assert.IsType<OkObjectResult>((await Controller().TrackRatings(null, null)).Result);
        Assert.Empty(Assert.IsType<List<TrackRatingDto>>(empty.Value));
    }

    [Fact]
    public async Task Errors_AreApiErrors()
    {
        var db = TestDatabase;
        db.SignIn();

        static string Error(object? r) => Assert.IsType<ApiError>(r).Error;

        var noContext = Assert.IsType<BadRequestObjectResult>((await Controller().RateTrack(db.LilSouljah.Id, Like() with { SeedTrackId = null })).Result);
        Assert.Equal("Choose a seed track or a playlist.", Error(noContext.Value));
        var track = Assert.IsType<NotFoundObjectResult>((await Controller().RateTrack(Guid.NewGuid(), Like())).Result);
        Assert.Equal("Track not found.", Error(track.Value));
        var seed = Assert.IsType<NotFoundObjectResult>((await Controller().RateTrack(db.LilSouljah.Id, Like() with { SeedTrackId = Guid.NewGuid() })).Result);
        Assert.Equal("Seed track not found.", Error(seed.Value));
        var playlist = Assert.IsType<NotFoundObjectResult>((await Controller().RateTrack(db.LilSouljah.Id, Like() with { SeedTrackId = null, PlaylistId = Guid.NewGuid() })).Result);
        Assert.Equal("Playlist not found.", Error(playlist.Value));
        var none = Assert.IsType<NotFoundObjectResult>(await Controller().ClearTrackRating(db.LilSouljah.Id, db.Believe.Id, null));
        Assert.Equal("No rating to remove.", Error(none.Value));
        Assert.IsType<BadRequestObjectResult>(await Controller().ClearTrackRating(db.LilSouljah.Id, null, null));
    }
}
