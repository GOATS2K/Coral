using Xunit;

namespace Coral.Services.Tests;

public class SongListTests
{
    private readonly SongList _songs = new();

    [Theory]
    [InlineData("The Wolves (Lenzman Remix)", new[] { "Amy Steele", "Lenzman" }, false)] // the compilation credits the remixer
    [InlineData("the wolves (lenzman remix) ", new[] { "AMY STEELE" }, false)]
    [InlineData("The Wolves", new[] { "Amy Steele" }, true)] // another version
    [InlineData("The Wolves (Lenzman Remix)", new[] { "Someone Else" }, true)] // another song with the same title
    public void TheSameSongIsTheSameTitleWithAnArtistInCommon(string title, string[] artists, bool isNew)
    {
        Assert.True(_songs.TryAdd("The Wolves (Lenzman Remix)", ["Amy Steele"]));
        Assert.Equal(isNew, _songs.TryAdd(title, artists));
    }

    [Fact]
    public void AnArtistOnlyTheCompilationCreditsCountsFromThenOn()
    {
        _songs.TryAdd("The Wolves", ["Amy Steele"]);
        _songs.TryAdd("The Wolves", ["Amy Steele", "Lenzman"]);
        Assert.False(_songs.TryAdd("The Wolves", ["Lenzman"]));
    }

    [Fact]
    public void WithoutArtistsTheTitleDecides()
    {
        Assert.True(_songs.TryAdd("Untitled", []));
        Assert.False(_songs.TryAdd("Untitled", []));
        Assert.True(_songs.TryAdd("Untitled", ["Satl"]));
    }
}
