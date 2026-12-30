using System.Net;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

[Collection(nameof(Snapshots))]
public class CoverColorsTests
{
    private static readonly Color Ink = Color.Parse("#10141A");
    public static TheoryData<double> Hues() => new() { 0, 5, 30, 60, 90, 120, 180, 210, 240, 270, 300, 330 };

    [Theory, MemberData(nameof(Hues))]
    public void AccentFill_KeepsItsLabelReadable(double hue)
    {
        var c = new CoverColors(hue, 1);
        Assert.True(CoverColors.Contrast(c.AccentFill(light: false), Ink) >= 4.5);
        Assert.True(CoverColors.Contrast(c.AccentFill(light: true), Colors.White) >= 4.5);
    }

    [AvaloniaTheory, MemberData(nameof(Hues))]
    public void AccentText_ReadsOnTheTopOfTheWash(double hue)
    {
        var c = new CoverColors(hue, 1);
        Assert.True(CoverColors.Contrast(c.AccentText(light: false), c.Wash(light: false)[0].Color) >= 4.5);
        Assert.True(CoverColors.Contrast(c.AccentText(light: true), c.Wash(light: true)[0].Color) >= 4.5);
        Assert.True(CoverColors.Contrast(c.SecondaryOnWash(light: false), c.Wash(light: false)[0].Color) >= 4.5);
    }

    [Theory, MemberData(nameof(Hues))]
    public void SecondaryOnWash_Reaches46OnTheWashTop(double hue)
    {
        var c = new CoverColors(hue, 1);
        // Dark: against the top band's luminance cap, .075; light: against hsl(h 32% 84%).
        var dark = CoverColors.Luminance(c.SecondaryOnWash(light: false));
        Assert.True((dark + 0.05) / (0.075 + 0.05) >= 4.6, $"dark {dark}");
        Assert.True(CoverColors.Contrast(c.SecondaryOnWash(light: true), CoverColors.Hsl(hue, 0.32, 0.84)) >= 4.6);
        // The lowest (dark) / highest (light) lightness that does: one 8-bit step further fails.
        Assert.InRange((dark + 0.05) / 0.125, 4.6, 4.9);
    }

    [AvaloniaTheory, MemberData(nameof(Hues))]
    public void DarkWash_StaysUnderItsLuminanceCaps(double hue)
    {
        var stops = new CoverColors(hue, 1).Wash(light: false);
        Assert.True(CoverColors.Luminance(stops[0].Color) <= 0.0755);
        Assert.True(CoverColors.Luminance(stops[1].Color) <= 0.0555);
        Assert.True(CoverColors.Luminance(stops[2].Color) <= 0.0325);
    }

    [Fact]
    public void FromPixels_PicksTheColourfulAreaOverGrey()
    {
        var pixels = new List<Rgb>();
        for (var i = 0; i < 4800; i++) pixels.Add(new Rgb(0.5, 0.5, 0.5));
        for (var i = 0; i < 1600; i++) pixels.Add(new Rgb(0.12, 0.24, 0.86));

        var c = CoverColors.FromPixels(pixels);

        Assert.InRange(c.Hue, 220, 240);
    }

    [Fact]
    public void FromPixels_WithNothing_IsCoral() => Assert.Equal(CoverColors.None, CoverColors.FromPixels([]));
}

public class ApiHelperTests
{
    [Theory]
    [InlineData("saturn", "http://saturn/")]
    [InlineData("100.80.166.36:5031", "http://100.80.166.36:5031/")]
    [InlineData(" https://coral.example.com/ ", "https://coral.example.com/")]
    [InlineData("http://host/coral", "http://host/coral/")]
    public void Normalize_MakesABaseUri(string typed, string expected) =>
        Assert.Equal(expected, CoralApi.Normalize(typed)!.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("ftp://host")]
    public void Normalize_RejectsWhatCantBeAServer(string typed) => Assert.Null(CoralApi.Normalize(typed));

    [Theory]
    [InlineData("{\"error\":\"Nope\"}", "Nope")]
    [InlineData("{\"message\":\"Old style\"}", "Old style")]
    [InlineData("<html>", "The server answered with an error (502).")]
    public void ErrorFrom_ReadsEitherShape(string body, string expected) =>
        Assert.Equal(expected, CoralApi.ErrorFrom(body, HttpStatusCode.BadGateway).Error);
}

public class FormattingTests
{
    [Theory]
    [InlineData(new[] { "A" }, "A")]
    [InlineData(new[] { "A", "B" }, "A & B")]
    [InlineData(new[] { "A", "B", "C" }, "A, B & C")]
    public void ArtistLine_JoinsNames(string[] names, string expected) => Assert.Equal(expected, ModelExtensions.ArtistLine(names));

    [Theory]
    [InlineData(254, "4:14")]
    [InlineData(3723, "1:02:03")]
    public void Time_FormatsClock(double seconds, string expected) => Assert.Equal(expected, ModelExtensions.Time(seconds));

    /// <summary>The user: long mixes were cut off in the player bar. A track an hour or longer reads h:mm:ss on both sides.</summary>
    [Fact]
    public void ALongTracksClockShowsHoursAndHasRoom()
    {
        Assert.Equal("0:05:12", ModelExtensions.Time(312, hours: true));
        Assert.Equal("2:00:00", ModelExtensions.Time(7200));
        var shell = new ShellViewModel(new Coral.Desktop.Playback.Player(new FakeEngine(), () => null),
            new SessionStore(Path.Combine(Path.GetTempPath(), "coral-np-" + Guid.NewGuid())), null);
        var player = shell.Player;
        var np = shell.NowPlaying;
        Assert.Equal(36, np.TimeWidth);
        player.Duration = 7384;
        player.Position = 312;
        Assert.Equal("0:05:12", np.Elapsed);
        Assert.Equal("-1:57:52", np.EndTime);
        Assert.Equal(52, np.TimeWidth);
    }

    /// <summary>The user: the volume never started at 100%. Full on a first start; the saved volume after that.</summary>
    [Fact]
    public async Task VolumeStartsFullThenRemembersTheLastOne()
    {
        // Under the per-run test folder, which the run cleans up.
        var root = Path.Combine(TestTemp.Root, "coral-vol-" + Guid.NewGuid());
        ShellViewModel Start() => new(new Coral.Desktop.Playback.Player(new FakeEngine(), () => null),
            new SessionStore(Path.Combine(root, "s")), null, new PreferencesStore(Path.Combine(root, "p")));
        var first = Start();
        Assert.Equal(100, first.Player.Volume);
        first.Player.Volume = 35;
        // Saved once the slider rests (400 ms): wait for the file itself rather than a fixed time (CI runners are slower,
        // and Prefs changes before the file is written).
        var saved = new PreferencesStore(Path.Combine(root, "p"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (saved.Load().Volume != 35 && clock.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(50);
        Assert.Equal(35, Start().Player.Volume);
    }

    [Theory]
    [InlineData(24, "24 sec")]
    [InlineData(59, "59 sec")]
    [InlineData(60, "1 min")]
    [InlineData(2399, "39 min")]
    [InlineData(4320, "1 h 12 min")]
    [InlineData(4559, "1 h 15 min")]
    [InlineData(7200, "2 h")]
    [InlineData(7259, "2 h")]
    public void Length_FormatsDuration(int seconds, string expected) => Assert.Equal(expected, ModelExtensions.Length(seconds));

    [Fact]
    public void DetailsLine_LeadsWithTheGenreMostTracksShare()
    {
        AlbumDto Album(params string?[] genres) => new()
        {
            Id = Guid.NewGuid(), Name = "A", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false,
            Genres = [], Tracks = genres.Select(g => Make.Track("t", seconds: 300, genre: g)).ToList(),
        };

        Assert.Equal("Drum & Bass · 2021 · 3 tracks · 15 min", AlbumPageViewModel.DetailsLine(Album("Drum & Bass", "Drum & Bass", null)));
        Assert.Equal("2021 · 2 tracks · 10 min", AlbumPageViewModel.DetailsLine(Album("Drum & Bass", "House")));        // A multi-value tag counts as its first value.
        Assert.Equal("Dancehall · 2021 · 3 tracks · 15 min", AlbumPageViewModel.DetailsLine(Album("Dancehall; Reggae", "Dancehall/Ragga", " Dancehall , Pop")));
    }

    [Theory]
    [InlineData("Dancehall;Reggae", "Dancehall")]
    [InlineData("Hip-Hop / Rap", "Hip-Hop")]
    [InlineData("Rock, Pop", "Rock")]
    [InlineData(" House ", "House")]
    [InlineData(";Reggae", null)]
    [InlineData(null, null)]
    public void FirstGenre_CutsAtTheFirstSeparator(string? tag, string? expected) => Assert.Equal(expected, AlbumPageViewModel.FirstGenre(tag));
}

public class RecommendTests
{
    [Fact]
    public void MoreLikeThis_DropsTheTrackItsAlbumAndDuplicates()
    {
        var album = Guid.NewGuid();
        var current = Make.Track("Now", album);
        var sameAlbum = Make.Track("Sibling", album);
        var a = Make.Track("Other", artist: "X");
        var dupe = Make.Track("other ", artist: "X");

        var result = Recommend.MoreLikeThis([current, sameAlbum, a, dupe], current);

        Assert.Equal([a], result);
    }

    [Fact]
    public void Shared_PrefersTracksInSeveralLists()
    {
        var shared = Make.Track("Shared");
        var onlyA = Make.Track("A");
        var onlyB = Make.Track("B");

        var result = Recommend.Shared([[onlyA, shared], [onlyB, shared]]);

        Assert.Equal([shared], result);
    }
}
