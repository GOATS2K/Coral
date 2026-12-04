using Coral.Database.Models;
using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

public class ArtistCreditsTests
{
    [Fact]
    public void Parse_KeepsTheOrderOfTheArtistTag()
    {
        Assert.Equal(
            [new ArtistCredit("Pola", ArtistRole.Main), new ArtistCredit("Bryson", ArtistRole.Main)],
            ArtistCredits.Parse("Pola & Bryson", "Ends"));
        Assert.Equal(
            [new ArtistCredit("Bryson", ArtistRole.Main), new ArtistCredit("Pola", ArtistRole.Main)],
            ArtistCredits.Parse("Bryson & Pola", "Ends"));
    }

    [Fact]
    public void Parse_MainArtistsThenFeaturedThenRemixers()
    {
        var credits = ArtistCredits.Parse("Zed, Alpha", "Song (feat. Mid & Kappa) (Beta Remix)");

        Assert.Equal(
            [
                new ArtistCredit("Zed", ArtistRole.Main),
                new ArtistCredit("Alpha", ArtistRole.Main),
                new ArtistCredit("Mid", ArtistRole.Guest),
                new ArtistCredit("Kappa", ArtistRole.Guest),
                new ArtistCredit("Beta", ArtistRole.Remixer),
            ],
            credits);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_NoArtistTag_IsUnknownArtist(string? tag)
    {
        Assert.Equal([new ArtistCredit("Unknown Artist", ArtistRole.Main)], ArtistCredits.Parse(tag, "Song"));
    }

    [Fact]
    public void Parse_RepeatedName_CountsOnce()
    {
        Assert.Equal(
            [new ArtistCredit("Pola", ArtistRole.Main), new ArtistCredit("Bryson", ArtistRole.Main)],
            ArtistCredits.Parse("Pola & Bryson, Pola", "Song"));
    }
}
