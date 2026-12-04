using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Tests;

/// <summary>iOS R77 playing text and the R78 colour tween's premise.</summary>
[Collection(nameof(Snapshots))]
public class MotionTests
{
    private static readonly Color White = Colors.White;

    [Theory]
    [InlineData(55)]  // yellow
    [InlineData(120)] // green
    [InlineData(185)] // cyan
    public void LightPlayingTextClearsFiveToOneOnYellowGreenAndCyan(double hue)
    {
        var c = new CoverColors(hue, 1).PlayingText(light: true);
        Assert.True(CoverColors.Luminance(c) <= 0.11);
        Assert.True(CoverColors.Contrast(c, White) >= 5);
    }

    [Theory]
    [InlineData(0)]   // red
    [InlineData(225)] // blue
    public void LightPlayingTextKeepsRedsAndBluesAt36(double hue) =>
        Assert.Equal(CoverColors.Hsl(hue, 0.35, 0.36), new CoverColors(hue, 1).PlayingText(light: true));

    [Fact]
    public void DarkPlayingTextIsTheAccentText()
    {
        var c = new CoverColors(120, 1);
        Assert.Equal(c.AccentText(false), c.PlayingText(false));
    }

    /// <summary>Lighting tweens by changing a published brush's colour in place; the screen has to follow.</summary>
    [AvaloniaFact]
    public void ChangingABrushColourInPlaceRepaints()
    {
        var brush = new SolidColorBrush(Colors.Red);
        var window = new Window { Width = 20, Height = 20, Content = new Rectangle { Fill = brush } };
        window.Show();
        Assert.Equal(Colors.Red, Pixel(window));
        brush.Color = Colors.Blue;
        Assert.Equal(Colors.Blue, Pixel(window));
    }

    private static Color Pixel(Window w)
    {
        using var frame = w.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        using var bmp = SkiaSharp.SKBitmap.Decode(stream);
        var p = bmp.GetPixel(bmp.Width / 2, bmp.Height / 2);
        return Color.FromRgb(p.Red, p.Green, p.Blue);
    }
}

/// <summary>R78 on the Now playing panel, driven through a real track change.</summary>
[Collection(nameof(Snapshots))]
public class TrackChangeTests
{
    private sealed record Setup(Coral.Desktop.Views.NowPlayingPanel Panel, Coral.Desktop.Playback.Player Player);
    private sealed record Sample(double Ms, double Opacity, string? Title);

    private static Setup Panel()
    {
        Coral.Desktop.ViewModels.ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        shell = new Coral.Desktop.ViewModels.ShellViewModel(player,
            new Coral.Desktop.Services.SessionStore(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "coral-motion-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = Make.Api(),
        };
        player.Play([new(Make.Track("One"), null), new(Make.Track("Two"), null)]);
        var panel = new Coral.Desktop.Views.NowPlayingPanel { DataContext = shell.NowPlaying };
        new Window { Width = 360, Height = 800, Content = panel }.Show();
        return new Setup(panel, player);
    }

    private static TextBlock Title(Control panel) => panel.FindControl<TextBlock>("TitleText")!;
    private static StackPanel Text(Control panel) => panel.FindControl<StackPanel>("TrackText")!;

    [AvaloniaFact]
    public void TheTitleFadesOutSwapsAndFadesIn()
    {
        Motion.Override = false;
        var (panel, player) = Panel();
        Assert.Equal("One", Title(panel).Text);
        for (var i = 0; i < 5; i++) // warm up the first renders, so the samples below are 10 ms apart
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        player.Next();
        var samples = new List<Sample>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // 500ms covers the fade (120 out, 180 in).
        while (clock.ElapsedMilliseconds < 500)
        {
            Thread.Sleep(10);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(); // headless animations move only on a forced tick
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            samples.Add(new Sample(clock.Elapsed.TotalMilliseconds, Text(panel).Opacity, Title(panel).Text));
        }
        // Still "One" while it fades out, then "Two" fading in, then settled.
        Assert.Contains(samples, s => s.Title == "One" && s.Opacity < 1);
        Assert.Contains(samples, s => s.Title == "Two" && s.Opacity < 1);
        Assert.Equal("Two", samples[^1].Title);
        // The headless render timer stops when nothing subscribes and restarts its stopwatch from zero, so the last
        // animated value can stall just short of 1 (Avalonia.Headless RenderTimer.StartCore). What has to hold: the
        // fade got nearly all the way, and the base value it lands on is 1.
        Assert.True(samples[^1].Opacity > 0.9, $"opacity {samples[^1].Opacity}");
        Assert.Equal(1.0, Text(panel).GetBaseValue(Avalonia.Visual.OpacityProperty));
        var swap = samples.First(s => s.Title == "Two").Ms;
        Assert.InRange(swap, 100, 250);
    }

    [AvaloniaFact]
    public void ReducedMotionSwapsAtOnce()
    {
        Motion.Override = true;
        var (panel, player) = Panel();
        player.Next();
        Assert.Equal("Two", Title(panel).Text);
        Assert.Equal(1, Text(panel).Opacity);
    }
}
