using Coral.Api.Controllers;
using Coral.Dto;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>GET api/tracks/group: one label, genre, year or the compilations, else 400; a label or genre that is gone, 404.</summary>
public class TrackGroupControllerTests
{
    private readonly ITrackGroupService _groups = Substitute.For<ITrackGroupService>();

    private TracksController Tracks() => new(Substitute.For<ILibraryService>(), null!, _groups, null!, null!, null!);

    [Fact]
    public async Task NoneOrTwo_IsABadRequest()
    {
        foreach (var answer in new[]
                 {
                     await Tracks().GroupTracks(),
                     await Tracks().GroupTracks(labelId: Guid.NewGuid(), year: 2020),
                     await Tracks().GroupTracks(genreId: Guid.NewGuid(), compilations: true),
                 })
        {
            var bad = Assert.IsType<BadRequestObjectResult>(answer.Result);
            Assert.Equal("Choose one label, genre, year or the compilations.", Assert.IsType<ApiError>(bad.Value).Error);
        }
        await _groups.DidNotReceiveWithAnyArgs().GetTracks(default!, default, default, default);
    }

    [Fact]
    public async Task Gone_IsNotFound_AndTheLimitStaysUnder500()
    {
        _groups.GetTracks(Arg.Any<TrackGroup>(), Arg.Any<ReleaseOrder>(), Arg.Any<bool>(), Arg.Any<int>())
            .Returns(new TrackGroupTracks(TrackGroupOutcome.LabelNotFound, []));
        var label = Guid.NewGuid();

        var answer = await Tracks().GroupTracks(labelId: label, order: ReleaseOrder.Oldest, shuffle: true, limit: 9000);

        Assert.Equal("Label not found.", Assert.IsType<ApiError>(Assert.IsType<NotFoundObjectResult>(answer.Result).Value).Error);
        await _groups.Received().GetTracks(new TrackGroup(LabelId: label), ReleaseOrder.Oldest, true, 500);
    }
}
