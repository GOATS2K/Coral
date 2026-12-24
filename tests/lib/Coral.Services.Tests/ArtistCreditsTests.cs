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

    // MARK: "feat." always means a guest (task 463)

    private static ArtistCredit Main(string name) => new(name, ArtistRole.Main);
    private static ArtistCredit Guest(string name) => new(name, ArtistRole.Guest);
    private static ArtistCredit Remixer(string name) => new(name, ArtistRole.Remixer);

    [Theory]
    [InlineData("Song (feat. Mid)")]
    [InlineData("Song (ft. Mid)")]
    [InlineData("Song (featuring Mid)")]
    [InlineData("Song [feat. Mid]")]
    [InlineData("Song [Ft. Mid]")]
    [InlineData("Song feat. Mid")]
    [InlineData("Song ft. Mid")]
    [InlineData("Song featuring Mid")]
    public void Parse_FeatInTheTitle_IsAGuest(string title)
    {
        Assert.Equal([Main("Zed"), Guest("Mid")], ArtistCredits.Parse("Zed", title));
    }

    [Fact]
    public void Parse_BareFeatThenARemix_GivesAGuestAndARemixer()
    {
        Assert.Equal([Main("Zed"), Guest("Mid"), Remixer("Beta")], ArtistCredits.Parse("Zed", "Song feat. Mid (Beta Remix)"));
    }

    [Fact]
    public void Parse_BracketsInsideAGuestsName_Stay()
    {
        Assert.Equal([Main("Zed"), Guest("Mid (UK)")], ArtistCredits.Parse("Zed", "Song (feat. Mid (UK))"));
    }

    [Fact]
    public void Parse_FeatInTheArtistTag_MakesAGuest()
    {
        Assert.Equal([Main("Zed"), Guest("Mid")], ArtistCredits.Parse("Zed feat. Mid", "Song"));
        Assert.Equal([Main("Zed"), Guest("Mid")], ArtistCredits.Parse("Zed ft. Mid", "Song"));
        Assert.Equal([Main("Zed"), Guest("Mid")], ArtistCredits.Parse("Zed featuring Mid", "Song"));
    }

    [Fact]
    public void Parse_TwoMainsAndAFeat_InTheArtistTag()
    {
        Assert.Equal([Main("Zed"), Main("Alpha"), Guest("Mid")], ArtistCredits.Parse("Zed & Alpha feat. Mid", "Song"));
    }

    [Fact]
    public void Parse_SameGuestInTagAndTitle_IsCreditedOnce()
    {
        Assert.Equal([Main("Zed"), Guest("Mid")], ArtistCredits.Parse("Zed feat. Mid", "Song (feat. Mid)"));
    }

    [Theory]
    [InlineData("Defeated")]
    [InlineData("Left Behind")]
    [InlineData("Swift Feather")]
    [InlineData("Soft Lights")]
    [InlineData("Feature Length")]
    public void Parse_WordsThatOnlyHoldFeat_AreLeftAlone(string title)
    {
        Assert.Equal([Main("Zed")], ArtistCredits.Parse("Zed", title));
        Assert.Equal([Main(title)], ArtistCredits.Parse(title, "Song"));
    }

    [Fact]
    public void Parse_FeatWithoutADotOutsideBrackets_IsLeftAlone()
    {
        Assert.Equal([Main("Zed")], ArtistCredits.Parse("Zed", "Song feat Mid"));
    }

    [Fact]
    public void Parse_NeverSplitNameWithFeat_StaysWhole()
    {
        var rules = new ArtistNameRules(["Band feat. Choir"], new Dictionary<string, string>());

        Assert.Equal([Main("Band feat. Choir")], ArtistCredits.Parse("Band feat. Choir", "Song", rules));
        Assert.Equal([Main("Band feat. Choir"), Guest("Mid")], ArtistCredits.Parse("Band feat. Choir feat. Mid", "Song", rules));
    }
}
