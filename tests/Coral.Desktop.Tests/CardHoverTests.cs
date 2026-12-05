using Avalonia.Media;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>W15: the card's play circle colour, and its play-from-start action.</summary>
public class CardHoverTests
{
    private static Rgb C(int r, int g, int b) => new(r / 255.0, g / 255.0, b / 255.0);

    private static IReadOnlyList<Rgb> Many(Rgb c, int n) => Enumerable.Repeat(c, n).ToList();

    [Fact]
    public void ASaturatedCoverIsCappedAt40Percent()
    {
        var fill = DominantColour.From(Many(C(255, 0, 0), 100)).Fill;
        var hls = DominantColour.Hls(C(fill.R, fill.G, fill.B));
        Assert.InRange(hls.S, 0.38, 0.42);
        Assert.InRange(hls.H, 0.0, 0.02);
    }

    [Fact]
    public void MostlyGreyCoversGetAGreyCircle()
    {
        var pixels = Many(C(128, 128, 128), 90).Concat(Many(C(0, 0, 255), 10)).ToList();
        var fill = DominantColour.From(pixels).Fill;
        Assert.Equal(fill.R, fill.G);
        Assert.Equal(fill.G, fill.B);
    }

    [Fact]
    public void LightnessIsClampedAndTheGlyphHasTheMostContrast()
    {
        var pale = DominantColour.From(Many(C(250, 220, 220), 50));
        Assert.InRange(DominantColour.Hls(C(pale.Fill.R, pale.Fill.G, pale.Fill.B)).L, 0.70, 0.73);
        Assert.Equal(DominantColour.DarkGlyph, pale.Glyph);
        var deep = DominantColour.From(Many(C(30, 20, 70), 50));
        Assert.InRange(DominantColour.Hls(C(deep.Fill.R, deep.Fill.G, deep.Fill.B)).L, 0.31, 0.34);
        Assert.Equal(Colors.White, deep.Glyph);
    }

    [Fact]
    public void BlackAndWhiteCoversFallBackToGrey()
    {
        var fill = DominantColour.From(Many(C(0, 0, 0), 50).Concat(Many(C(255, 255, 255), 50)).ToList()).Fill;
        Assert.Equal(fill.R, fill.B);
    }

    [Fact]
    public async Task PlayFromStartPlaysTheAlbumFromItsFirstTrack()
    {
        var engine = new FakeEngine();
        ShellViewModel? shell = null;
        var player = new Player(engine, () => shell?.Api) { Autoplay = false };
        var api = Make.Api();
        shell = new ShellViewModel(player, new SessionStore(Path.Combine(Path.GetTempPath(), "coral-card-tests", Guid.NewGuid().ToString("N"))), null) { Api = api };
        var id = Guid.NewGuid();
        var one = Make.Track("One", id) with { TrackNumber = 1 };
        var two = Make.Track("Two", id) with { TrackNumber = 2 };
        api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false, Tracks = [two, one], Genres = [],
        }));
        var target = new AlbumTarget(id, "Album", [], null);
        Assert.False(shell.IsPlayingFrom(target));
        await shell.PlayFromStart(target);
        Assert.Equal("One", player.Current?.Track.Title);
        Assert.True(shell.IsPlayingFrom(target));
        Assert.False(shell.IsPlayingFrom(new AlbumTarget(Guid.NewGuid(), "Other", [], null)));
    }
}
