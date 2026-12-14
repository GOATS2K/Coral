using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>The view-test helper: accent brushes in place, the sign-in loads clean, and a primary button drawn in colour.</summary>
[Collection(nameof(Snapshots))]
public class ViewShellTests
{
    [AvaloniaFact]
    public async Task TheAccentIsTheCoralDefault()
    {
        var ui = await ViewShell.Create();
        var coral = CoverColors.None.AccentFill(ui.Lighting.IsLight);
        foreach (var key in new[] { "Now.AccentFill", "Page.AccentFill" })
        {
            Assert.True(Application.Current!.TryGetResource(key, null, out var brush), $"{key} is missing");
            Assert.Equal(coral, Assert.IsType<SolidColorBrush>(brush).Color);
        }
    }

    [AvaloniaFact]
    public async Task TheSignInLoadsRunCleanOnTheFakeApi()
    {
        Assert.False((await ViewShell.Create()).Shell.IsAdmin);
        Assert.True((await ViewShell.Create(Make.Api(admin: true))).Shell.IsAdmin);
    }

    /// <summary>Tasks 98 and 106: without Lighting a dialog's primary button had no fill. Measured on the rendered pixels.</summary>
    [AvaloniaFact]
    public async Task ADialogsPrimaryButtonIsDrawnInTheAccent()
    {
        var ui = await ViewShell.Create();
        var window = ui.Window();
        try
        {
            ui.Shell.Modal = new RenameDeviceDialog("Desk", _ => Task.CompletedTask);
            Button? save = null;
            await Pump(() => (save = window.GetVisualDescendants().OfType<Button>()
                .SingleOrDefault(b => b.Classes.Contains("primary") && b.Content as string == "Save" && b.IsEffectivelyVisible)) is not null);
            Assert.NotNull(save);
            await Pump(() => false, TimeSpan.FromMilliseconds(500)); // the dialog's fade
            var coral = CoverColors.None.AccentFill(ui.Lighting.IsLight);
            Assert.Equal(coral, Assert.IsAssignableFrom<ISolidColorBrush>(save.Background).Color);

            // Left of the label, inside the pill.
            var at = save.TranslatePoint(new Point(14, save.Bounds.Height / 2), window)!.Value;
            var pixel = Pixel(window, at);
            Assert.True(Near(pixel, coral), $"the Save button draws {pixel}, not the accent {coral}");
            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, "view-shell-dialog.png"));
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static bool Near(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 2 && Math.Abs(a.G - b.G) <= 2 && Math.Abs(a.B - b.B) <= 2;

    private static Color Pixel(Window w, Point at)
    {
        using var frame = w.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream);
        stream.Position = 0;
        using var bmp = SkiaSharp.SKBitmap.Decode(stream);
        var scale = bmp.Width / w.Bounds.Width;
        var p = bmp.GetPixel((int)(at.X * scale), (int)(at.Y * scale));
        return Color.FromRgb(p.Red, p.Green, p.Blue);
    }

    private static async Task Pump(Func<bool> until, TimeSpan? max = null)
    {
        var end = DateTime.UtcNow + (max ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
