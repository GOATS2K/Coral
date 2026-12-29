using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>The transport stays in the middle of the player bar, at every width and with every text beside it.</summary>
[Collection(nameof(Snapshots))]
public class PlayerBarLayoutTests
{
    [AvaloniaFact]
    public async Task TheControlsStayInTheMiddle()
    {
        var ui = await ViewShell.Create();
        var window = ui.Window();
        try
        {
            ui.Shell.Play([Make.Track("Need U"), Make.Track("A second track with a very long title that needs all the room it can get")], 0, null);
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            var bar = window.GetVisualDescendants().OfType<PlayerBar>().Single();
            var off = new List<string>();
            foreach (var error in new[] { null, "Can’t reach your Coral server. Retrying…" })
            foreach (var width in Enumerable.Range(0, 60).Select(i => 768.0 + i * 31).Concat([1440, 1863, 1440, 1200, 1863, 1040, 2560, 1863, 900, 1863]))
            {
                ui.Shell.Player.Error = error;
                window.Width = width;
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(40));
                var transport = Named(bar, "Transport");
                var middle = transport.TranslatePoint(new Point(transport.Bounds.Width / 2, 0), window)!.Value.X;
                if (Math.Abs(middle - window.Bounds.Width / 2) > 1) off.Add($"{window.Bounds.Width:0} wide, error {error is not null}: middle at {middle:0}, not {window.Bounds.Width / 2:0} (transport {transport.Bounds.Width:0})");
                // Nothing runs into its neighbour or past the bar's edge.
                var tools = Named(bar, "Tools");
                var needs = tools.GetVisualChildren().OfType<Control>().Where(c => c.IsVisible).ToList();
                var left = needs.Min(c => c.TranslatePoint(default, window)!.Value.X);
                var right = needs.Max(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), window)!.Value.X);
                var end = transport.TranslatePoint(new Point(transport.Bounds.Width, 0), window)!.Value.X;
                if (left < end - 1 || right > window.Bounds.Width - 15) off.Add($"{window.Bounds.Width:0} wide: the right group is at {left:0} to {right:0}, the controls end at {end:0}");
                var buttons = Named(bar, "Buttons").GetVisualChildren().OfType<Control>().ToList();
                if (buttons[^1].TranslatePoint(new Point(buttons[^1].Bounds.Width, 0), window)!.Value.X > end + 1) off.Add($"{window.Bounds.Width:0} wide: the buttons don't fit");
                if (Named(bar, "VolumeSlider").IsEffectivelyVisible == ui.Shell.Tablet) off.Add($"{window.Bounds.Width:0} wide: volume slider {!ui.Shell.Tablet} expected");
                if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } shots && width is (768 or 900 or 1863))
                {
                    Directory.CreateDirectory(shots);
                    window.CaptureRenderedFrame()?.Save(Path.Combine(shots, $"bar-{width:0}.png"));
                }
            }
            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, "bar.png"));
            }
            Assert.True(off.Count == 0, string.Join('\n', off));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The times beside the seek bar show whole, and a long title leaves the controls in the middle.</summary>
    [AvaloniaTheory]
    [InlineData(200)]
    [InlineData(29 * 60 + 31)]
    [InlineData(4507)]
    [InlineData(11 * 3600)]
    public async Task TheTimesAreNotCutOff(int seconds)
    {
        var ui = await ViewShell.Create();
        var window = ui.Window();
        try
        {
            ui.Shell.Play([Make.Track("A guest mix with a long name for a show on the radio (Guest Mix) [October 2026]", seconds: seconds)], 0, null);
            var bar = window.GetVisualDescendants().OfType<PlayerBar>().Single();
            foreach (var width in new double[] { 768, 1440, 2560, 3000 })
            {
                window.Width = width;
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(100));
                var transport = Named(bar, "Transport");
                var middle = transport.TranslatePoint(new Point(transport.Bounds.Width / 2, 0), window)!.Value.X;
                Assert.InRange(middle, window.Bounds.Width / 2 - 1, window.Bounds.Width / 2 + 1);
                foreach (var time in transport.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("num")))
                {
                    var needs = time.TextLayout.WidthIncludingTrailingWhitespace;
                    Assert.True(needs <= time.Bounds.Width + 0.01, $"{time.Text} needs {needs:0.0} and has {time.Bounds.Width:0.0} ({width} wide)");
                }
            }
            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"time-{seconds}.png"));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Play in the middle of the mini player, and the same 16 px under it as at its sides.</summary>
    [AvaloniaFact]
    public async Task TheMiniPlayerIsCentredWithRoomBelow()
    {
        var ui = await ViewShell.Create();
        var window = ui.Window();
        var mini = new MiniPlayerWindow(window) { DataContext = ui.Shell.NowPlaying };
        try
        {
            ui.Shell.Play([Make.Track("A track")], 0, null);
            mini.Show();
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(400));
            var play = mini.GetVisualDescendants().OfType<Button>().Single(b => b.Bounds.Width == 40);
            var middle = play.TranslatePoint(new Point(20, 40), mini)!.Value;
            Assert.Equal(mini.Bounds.Width / 2, middle.X, 1);
            Assert.InRange(mini.Bounds.Height - middle.Y, 14, 20);
            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                mini.CaptureRenderedFrame()?.Save(Path.Combine(dir, "mini.png"));
            }
        }
        finally
        {
            mini.Close();
            window.Close();
        }
    }

    private static Control Named(Visual root, string name) => root.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
}
