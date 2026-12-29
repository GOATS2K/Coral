using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;
using SkiaSharp;

namespace Coral.Desktop.Tests;

/// <summary>A spinner's arc turns around the middle of its own circle, measured on the rendered pixels.</summary>
[Collection(nameof(Snapshots))]
public class SpinnerTests
{
    [AvaloniaFact]
    public async Task TheArcStaysOnItsCircleWhileItTurns()
    {
        var ui = await ViewShell.Create();
        var window = ui.Window();
        try
        {
            ui.Shell.Api = null;
            ui.Shell.Welcome = new WelcomeViewModel(ui.Shell) { Starting = true };
            Shape? spinner = null;
            await ServerModeViewTests.Pump(() => (spinner = window.GetVisualDescendants().OfType<Shape>()
                .SingleOrDefault(c => AutomationProperties.GetName(c) == "Starting Coral" && c.IsEffectivelyVisible)) is not null,
                TimeSpan.FromSeconds(10));
            Assert.NotNull(spinner);

            // The middle of its box, which the turning doesn't move.
            var center = ((Visual)spinner.GetVisualParent()!).TranslatePoint(spinner.Bounds.Center, window)!.Value;
            var stroke = Assert.IsAssignableFrom<ISolidColorBrush>(spinner.Stroke).Color;
            var angles = new List<double>();
            for (var n = 0; n < 6; n++)
            {
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(120));
                var arc = Drawn(window, center, stroke, n);
                Assert.True(arc.Count > 10, $"frame {n} draws no arc");
                // 18 across with a stroke of 2: the line runs from 7 to 9 out, and its edges are blurred.
                Assert.All(arc, p => Assert.InRange(p.Length, 6, 10));
                angles.Add(Math.Atan2(arc.Average(p => p.Y), arc.Average(p => p.X)));
            }
            Assert.True(angles.Select(a => Math.Round(a, 1)).Distinct().Count() > 2, "the arc doesn't turn");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The pixels in the stroke's colour around <paramref name="center"/>, measured from it.</summary>
    private static List<Vector> Drawn(Avalonia.Controls.Window window, Point center, Color stroke, int n)
    {
        using var frame = window.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        using var bmp = SKBitmap.Decode(stream);
        var scale = bmp.Width / window.Bounds.Width;
        var found = new List<Vector>();
        for (var y = (int)((center.Y - 16) * scale); y < (center.Y + 16) * scale; y++)
            for (var x = (int)((center.X - 16) * scale); x < (center.X + 16) * scale; x++)
                if (bmp.GetPixel(x, y) is var p
                    && Math.Abs(p.Red - stroke.R) + Math.Abs(p.Green - stroke.G) + Math.Abs(p.Blue - stroke.B) < 60)
                    found.Add(new Point((x + .5) / scale, (y + .5) / scale) - center);
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            frame.Save(System.IO.Path.Combine(dir, $"spinner-{n}.png"));
        }
        return found;
    }
}
