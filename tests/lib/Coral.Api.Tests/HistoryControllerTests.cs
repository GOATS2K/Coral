using System.Security.Claims;
using Coral.Api.Controllers;
using Coral.Dto;
using Coral.Dto.History;
using Coral.Services;
using Coral.Services.Helpers;
using Coral.Services.LastFm;
using Coral.TestProviders;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>POST api/history/plays with an id and PUT api/history/plays/{id}: status codes and ApiError bodies.</summary>
public class HistoryControllerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private HistoryController Controller(Guid userId)
    {
        var context = TestDatabase.Context;
        var service = new HistoryService(context, Substitute.For<ILibraryService>(), new ScrobbleQueue(new LastFmKey("key", "secret")),
            new MemoryCache(new MemoryCacheOptions()), TimeProvider.System,
            new AlbumMappingHelper(context), new FavoritedMappingHelper(context));
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test"));
        return new HistoryController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    private static string Error(object? value) => Assert.IsType<ApiError>(value).Error;

    [Fact]
    public async Task LogWithId_ThenUpdate()
    {
        var alice = TestDatabase.SignIn("alice");
        var id = Guid.NewGuid();
        var log = new LogPlayRequest { Id = id, TrackId = TestDatabase.Believe.Id };

        Assert.IsType<NoContentResult>(await Controller(alice).LogPlay(log));
        Assert.IsType<NoContentResult>(await Controller(alice).LogPlay(log));
        Assert.IsType<NoContentResult>(await Controller(alice).UpdatePlay(id, new UpdatePlayRequest { ListenedSeconds = 150 }));
        Assert.IsType<NoContentResult>(await Controller(alice).UpdatePlay(id, new UpdatePlayRequest { ListenedSeconds = 20 }));
        Assert.IsType<NoContentResult>(await Controller(alice).UpdatePlay(id, new UpdatePlayRequest { ListenedSeconds = 0 }));

        var play = Assert.Single(await TestDatabase.Context.TrackPlays.AsNoTracking().ToListAsync());
        Assert.Equal(150, play.ListenedSeconds);
    }

    [Fact]
    public async Task Errors_AreApiErrors()
    {
        var alice = TestDatabase.SignIn("alice");
        var bob = TestDatabase.SignIn("bob");
        var id = Guid.NewGuid();
        await Controller(alice).LogPlay(new LogPlayRequest { Id = id, TrackId = TestDatabase.Believe.Id });

        var negative = Assert.IsType<BadRequestObjectResult>(
            await Controller(alice).UpdatePlay(id, new UpdatePlayRequest { ListenedSeconds = -1 }));
        Assert.Equal("listenedSeconds must be 0 or more.", Error(negative.Value));

        var othersPlay = Assert.IsType<NotFoundObjectResult>(
            await Controller(bob).UpdatePlay(id, new UpdatePlayRequest { ListenedSeconds = 100 }));
        Assert.Equal("Play not found.", Error(othersPlay.Value));
        var unknown = Assert.IsType<NotFoundObjectResult>(
            await Controller(alice).UpdatePlay(Guid.NewGuid(), new UpdatePlayRequest { ListenedSeconds = 100 }));
        Assert.Equal("Play not found.", Error(unknown.Value));

        var inUse = Assert.IsType<ConflictObjectResult>(
            await Controller(bob).LogPlay(new LogPlayRequest { Id = id, TrackId = TestDatabase.Believe.Id }));
        Assert.Equal("This play id is in use.", Error(inUse.Value));

        var track = Assert.IsType<NotFoundObjectResult>(
            await Controller(alice).LogPlay(new LogPlayRequest { Id = Guid.NewGuid(), TrackId = Guid.NewGuid() }));
        Assert.Equal("Track not found.", Error(track.Value));

        var seeds = Assert.IsType<BadRequestObjectResult>(await Controller(alice).LogPlay(new LogPlayRequest
        {
            Id = Guid.NewGuid(), TrackId = TestDatabase.Believe.Id,
            SeedTrackId = TestDatabase.BlankPages.Id, SeedPlaylistId = Guid.NewGuid(),
        }));
        Assert.Equal("Send one seed only.", Error(seeds.Value));

        Assert.Equal(0, (await TestDatabase.Context.TrackPlays.AsNoTracking().SingleAsync()).ListenedSeconds);
    }
}
