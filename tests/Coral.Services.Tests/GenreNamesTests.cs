using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

public class GenreNamesTests
{
    [Theory]
    [InlineData("Dancehall; Disco; Dub; Funk", new[] { "Dancehall", "Disco", "Dub", "Funk" })]
    [InlineData("Drum & Bass, 140 / Deep Dubstep / Grime, Trap / Wave",
        new[] { "Drum & Bass", "140", "Deep Dubstep", "Grime", "Trap", "Wave" })]
    [InlineData("Drum & Bass ", new[] { "Drum & Bass" })]
    [InlineData("R&B", new[] { "R&B" })]
    [InlineData("House;;  ; House / Disco", new[] { "House", "Disco" })]
    [InlineData(" ; / ", new string[0])]
    [InlineData("", new string[0])]
    [InlineData(null, new string[0])]
    public void Split_SplitsTrimsAndKeepsOrder(string? tag, string[] expected)
    {
        Assert.Equal(expected, GenreNames.Split(tag));
    }
}
