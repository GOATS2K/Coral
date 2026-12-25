using System.Reflection;
using Coral.Api.Controllers;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.TestProviders;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>POST api/tracks/{id}/analyse and api/albums/{id}/analyse: status codes and ApiError bodies.</summary>
public class AnalyseAgainControllerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private IAnalysisRequests Requests() =>
        new AnalysisRequests(TestDatabase.Context, Substitute.For<IEmbeddingService>(), new EmbeddingChannel());

    private TracksController Tracks() => new(Substitute.For<ILibraryService>(), Requests(), Substitute.For<ITrackGroupService>(), null!, null!, null!)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    private AlbumsController Albums() => new(Substitute.For<ILibraryService>(), null!, null!, null!, Requests())
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    [Fact]
    public async Task Track_Is202WithItsCount()
    {
        var result = Assert.IsType<AcceptedResult>((await Tracks().AnalyseTrack(TestDatabase.LilSouljah.Id)).Result);
        Assert.Equal(1, Assert.IsType<AnalysisQueuedDto>(result.Value).Tracks);
    }

    [Fact]
    public async Task Track_Unknown_Is404()
    {
        var result = Assert.IsType<NotFoundObjectResult>((await Tracks().AnalyseTrack(Guid.NewGuid())).Result);
        Assert.Equal("This track isn’t in the library.", Assert.IsType<ApiError>(result.Value).Error);
    }

    [Fact]
    public async Task Track_TooShort_Is400()
    {
        TestDatabase.LilSouljah.DurationInSeconds = 30;
        await TestDatabase.Context.SaveChangesAsync();

        var result = Assert.IsType<BadRequestObjectResult>((await Tracks().AnalyseTrack(TestDatabase.LilSouljah.Id)).Result);
        Assert.Equal("Only tracks from 1 to 15 minutes are analysed.", Assert.IsType<ApiError>(result.Value).Error);
    }

    [Fact]
    public async Task Album_Is202WithItsCount()
    {
        var result = Assert.IsType<AcceptedResult>(
            (await Albums().AnalyseAlbum(TestDatabase.ALittleWhileLonger.Id)).Result);
        Assert.True(Assert.IsType<AnalysisQueuedDto>(result.Value).Tracks > 0);
    }

    [Fact]
    public async Task Album_Unknown_Is404()
    {
        var result = Assert.IsType<NotFoundObjectResult>((await Albums().AnalyseAlbum(Guid.NewGuid())).Result);
        Assert.Equal("This album isn’t in the library.", Assert.IsType<ApiError>(result.Value).Error);
    }

    [Theory]
    [InlineData(typeof(TracksController), nameof(TracksController.AnalyseTrack))]
    [InlineData(typeof(AlbumsController), nameof(AlbumsController.AnalyseAlbum))]
    public void OnlyAdmins(Type controller, string action) =>
        Assert.NotNull(controller.GetMethod(action)!.GetCustomAttribute<AdminOnlyAttribute>());
}
