using Coral.Api.Controllers;
using Coral.Dto.Models;
using Coral.Services.Mixes;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

public class MixesControllerTests
{
    [Theory]
    [InlineData(-1, 0, 0, 1)]
    [InlineData(5, 1000, 5, 600)]
    public async Task APageOutOfRange_IsKeptInRange(int offset, int limit, int askedOffset, int askedLimit)
    {
        var mixes = Substitute.For<IMixService>();
        mixes.Page(default, default).ReturnsForAnyArgs(new MixPageDto());
        await new MixesController(mixes).MixTracks(offset, limit);
        await mixes.Received().Page(askedOffset, askedLimit);
    }
}
