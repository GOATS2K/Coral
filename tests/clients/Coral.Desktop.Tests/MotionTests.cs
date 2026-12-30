using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Tests;

/// <summary>The playing text and the premise of the colour tween, as on iOS.</summary>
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

    /// <summary>A spinner that turned in a hidden part of the window kept redrawing all of it, at half a CPU core.</summary>
    [AvaloniaFact]
    public void ASpinnerTurnsOnlyWhileItIsOnScreen()
    {
        var spinner = new Arc { Classes = { "spinner" }, Width = 22, Height = 22, Stroke = Brushes.Red };
        var page = new Panel { Children = { spinner } };
        var window = new Window { Width = 40, Height = 40, Content = page };
        window.Show();
        Assert.True(Turns(spinner));
        page.IsVisible = false;
        Assert.False(Turns(spinner));
        page.IsVisible = true;
        Assert.True(Turns(spinner));
        window.Close();
    }

    private static bool Turns(Arc spinner)
    {
        Dispatcher.UIThread.RunJobs();
        return spinner.RenderTransform is TransformGroup group
            && group.Children.OfType<RotateTransform>().Single().IsAnimating(RotateTransform.AngleProperty);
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
