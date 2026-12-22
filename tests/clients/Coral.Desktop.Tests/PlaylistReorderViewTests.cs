using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Reordering a playlist (#408), drawn by the real views on the real <c>coral</c> server, dark and light: a row at
/// rest, on hover, while dragged with the drop line, offline, and with keyboard focus. Makes its own playlist (one
/// track twice) and deletes it. Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
/// </summary>
[Collection(nameof(Snapshots))]
public class PlaylistReorderViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task ReorderStatesWithRealMusic()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = await RealServer.SignIn();
        var albums = (await api.Albums(3, 0)).Data;
        var tracks = new List<Guid>();
        foreach (var a in albums) tracks.AddRange((await api.Album(a.Id)).Tracks.Take(3).Select(t => t.Id));
        tracks.Add(tracks[1]); // the same track twice
        var playlist = await api.CreatePlaylist("Late night rollers", tracks);
        var ui = await ViewShell.Create(api, name: "playlist-reorder");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            shell.OpenPlaylist(playlist.Id, playlist.Name);
            await Pump(() => shell.CurrentPage is PlaylistPageViewModel { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
            await Pump(() => false, TimeSpan.FromSeconds(2));
            var view = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            var list = view.GetVisualDescendants().OfType<ItemsControl>().First();
            List<Button> Rows() => list.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr")).ToList();
            Rect Area() => list.TranslatePoint(default, window) is { } at ? new Rect(at.X - 8, at.Y - 8, list.Bounds.Width + 16, 6 * 52 + 16) : default;

            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                window.MouseMove(new Point(2, 2));
                await Save(window, $"{t}-page.png");
                await Crop(window, $"{t}-rest.png", Area());

                // Hover on the second row: the row hover fill and the handle at its right end.
                var second = Rows()[1];
                var mid = second.TranslatePoint(new Point(second.Bounds.Width / 2, 26), window)!.Value;
                window.MouseMove(mid);
                await Crop(window, $"{t}-hover.png", Area());

                // Dragged: the second row stays lifted (row hover fill), the drop line sits in the gap above row 5.
                var line = view.FindControl<Border>("DropLine");
                window.MouseMove(new Point(2, 2));
                if (line is not null)
                {
                    ((TrackRowViewModel)second.DataContext!).Dragging = true;
                    var fifth = Rows()[4];
                    line.Margin = new Thickness(12, fifth.TranslatePoint(default, list)!.Value.Y - 1, 12, 0);
                    line.IsVisible = true;
                    await Crop(window, $"{t}-dragging.png", Area());
                    ((TrackRowViewModel)second.DataContext!).Dragging = false;
                    line.IsVisible = false;
                }

                // Keyboard: focus on the second row (Alt+↑ and Alt+↓ move it).
                Rows()[1].Focus(NavigationMethod.Tab);
                await Crop(window, $"{t}-keyboard.png", Area());
                window.FocusManager?.ClearFocus();

                // Offline: the handle shows at .4 on hover.
                shell.Offline = true;
                await Pump(() => false, TimeSpan.FromMilliseconds(400));
                window.MouseMove(mid);
                await Crop(window, $"{t}-offline-hover.png", Area());
                window.MouseMove(new Point(2, 2));
                await Save(window, $"{t}-offline-page.png");
                shell.Offline = false;
            }
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = ThemeVariant.Default;
            Motion.Override = null;
            await api.DeletePlaylist(playlist.Id);
        }
    }

    private static async Task Save(TopLevel window, string name)
    {
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Dir!);
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
    }

    /// <summary>Saves the window's frame cut to <paramref name="area"/> (kept inside the window).</summary>
    private static async Task Crop(TopLevel window, string name, Rect area)
    {
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        using var frame = window.CaptureRenderedFrame();
        if (frame is null) return;
        Directory.CreateDirectory(Dir!);
        using var src = frame.Lock();
        var x = Math.Clamp((int)area.X, 0, src.Size.Width - 1);
        var y = Math.Clamp((int)area.Y, 0, src.Size.Height - 1);
        var w = Math.Clamp((int)area.Width, 1, src.Size.Width - x);
        var h = Math.Clamp((int)area.Height, 1, src.Size.Height - y);
        using var cut = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), src.Format, AlphaFormat.Premul);
        using (var dst = cut.Lock())
        {
            var row = new byte[w * 4];
            for (var r = 0; r < h; r++)
            {
                Marshal.Copy(src.Address + (y + r) * src.RowBytes + x * 4, row, 0, row.Length);
                Marshal.Copy(row, 0, dst.Address + r * dst.RowBytes, row.Length);
            }
        }
        cut.Save(Path.Combine(Dir!, name));
    }

    private static async Task Pump(Func<bool> until, TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
