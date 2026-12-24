using System.Reflection;
using Coral.Api.Controllers;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Coral.TestProviders;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>GET api/tracks/{id}/file: the file's path for admins (Show in Explorer on the server's computer).</summary>
public class TrackFileControllerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private TracksController Tracks()
    {
        var library = Substitute.For<ILibraryService>();
        library.GetTrack(Arg.Any<Guid>()).Returns(null as Coral.Database.Models.Track);
        library.GetTrack(TestDatabase.LilSouljah.Id).Returns(_ => TestDatabase.Context.Tracks
            .Include(t => t.AudioFile).First(t => t.Id == TestDatabase.LilSouljah.Id));
        return new(library, null!, null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    [Fact]
    public async Task GivesThePath()
    {
        var file = TestDatabase.Context.Tracks.Include(t => t.AudioFile).First(t => t.Id == TestDatabase.LilSouljah.Id).AudioFile;
        file.FilePath = "/music/Lil Souljah/01 Lil Souljah.flac";
        await TestDatabase.Context.SaveChangesAsync();

        var result = Assert.IsType<OkObjectResult>((await Tracks().TrackFile(TestDatabase.LilSouljah.Id)).Result);
        Assert.Equal("/music/Lil Souljah/01 Lil Souljah.flac", Assert.IsType<TrackFileDto>(result.Value).Path);
    }

    [Fact]
    public async Task Unknown_Is404()
    {
        var result = Assert.IsType<NotFoundObjectResult>((await Tracks().TrackFile(Guid.NewGuid())).Result);
        Assert.Equal("This track isn’t in the library.", Assert.IsType<ApiError>(result.Value).Error);
    }

    [Fact]
    public void OnlyAdmins() =>
        Assert.NotNull(typeof(TracksController).GetMethod(nameof(TracksController.TrackFile))!.GetCustomAttribute<AdminOnlyAttribute>());
}
