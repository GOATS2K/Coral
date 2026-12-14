using Coral.Api.Controllers;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.Helpers;
using Coral.TestProviders;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>GET/PUT/DELETE api/recommendations/excluded-tracks: status codes and ApiError bodies.</summary>
public class RecommendationExclusionsControllerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private RecommendationExclusionsController Controller() => new(
        new RecommendationExclusionService(TestDatabase.Context, new FavoritedMappingHelper(TestDatabase.Context)));

    [Fact]
    public async Task Put_ThenGet_ThenDelete()
    {
        var db = TestDatabase;
        db.SignIn();

        Assert.IsType<OkResult>(await Controller().ExcludeTrack(db.LilSouljah.Id));
        Assert.IsType<OkResult>(await Controller().ExcludeTrack(db.LilSouljah.Id));

        var get = Assert.IsType<OkObjectResult>((await Controller().ExcludedTracks()).Result);
        var list = Assert.IsType<List<ExcludedTrackDto>>(get.Value);
        Assert.Equal([db.LilSouljah.Id], list.Select(e => e.Track.Id));

        Assert.IsType<OkResult>(await Controller().IncludeTrack(db.LilSouljah.Id));
        var empty = Assert.IsType<OkObjectResult>((await Controller().ExcludedTracks()).Result);
        Assert.Empty(Assert.IsType<List<ExcludedTrackDto>>(empty.Value));
    }

    [Fact]
    public async Task Put_UnknownTrack_Is404WithApiError()
    {
        TestDatabase.SignIn();

        var result = Assert.IsType<NotFoundObjectResult>(await Controller().ExcludeTrack(Guid.NewGuid()));

        Assert.Equal("No track has that id.", Assert.IsType<ApiError>(result.Value).Error);
    }

    [Fact]
    public async Task Delete_TrackNotExcluded_Is404WithApiError()
    {
        var db = TestDatabase;
        db.SignIn();

        var result = Assert.IsType<NotFoundObjectResult>(await Controller().IncludeTrack(db.LilSouljah.Id));

        Assert.Equal("This track isn’t excluded.", Assert.IsType<ApiError>(result.Value).Error);
    }
}
