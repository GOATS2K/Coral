using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Renders the artist page on the kiruna coral server, as the web draws it: Nujabes (2 albums, one with Force Of
/// Nature) and Riya (an album whose tracks name other artists). The list in a wide window and a tablet-sized one,
/// scrolled so the small bar shows, a row under the mouse, and the grid with a release open beside the covers. Saves
/// PNGs to CORAL_VIEW_OUT; returns at once without the server.
/// </summary>
[Collection(nameof(Snapshots))]
public class ArtistDiscographyViewTests
{
    [AvaloniaFact]
    public async Task DrawTheArtistPage()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (RealServer.Url is null || dir is null) return;
        var api = await RealServer.SignIn();
        var albums = await api.AllAlbums();
        SimpleArtistDto ArtistOf(string album) => albums.First(a => a.Name == album).Artists[0];
        var nujabes = ArtistOf("Luv(sic) Hexalogy");
        var riya = ArtistOf("Sublimation (Deluxe Edition)");
        Motion.Override = true;
        var ui = await ViewShell.Create(api, name: "artist-page");
        var shell = ui.Shell;
        try
        {
            foreach (var (width, height, size) in new[] { (1440, 900, "wide"), (900, 1100, "tablet") })
            {
                var window = ui.Window(width, height);
                try
                {
                    Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
                    await Open(shell, nujabes, list: true);
                    await Save(window, dir, $"{size}-nujabes-list.png");
                    Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
                    await Save(window, dir, $"{size}-nujabes-list-light.png");
                    Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
                    await Open(shell, riya, list: true);
                    await Save(window, dir, $"{size}-riya-list.png");
                    Scroll(window, 900);
                    // The mouse on a row in the scrolled list: its highlight reaches past the cover's edge and the times.
                    var row = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr") && b.IsEffectivelyVisible)
                        .First(b => b.TranslatePoint(new Point(0, 0), window) is { Y: > 400 });
                    var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                    window.MouseMove(at, RawInputModifiers.None);
                    await Save(window, dir, $"{size}-riya-scrolled-hover.png");
                    window.MouseMove(new Point(1, 1), RawInputModifiers.None);
                    await Open(shell, nujabes, list: false);
                    OpenCard(shell, 0, 1);
                    await Settle(shell);
                    await Save(window, dir, $"{size}-nujabes-grid-open.png");
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            Motion.Override = null;
        }
    }

    private static async Task Open(ShellViewModel shell, SimpleArtistDto artist, bool list)
    {
        shell.OpenArtist(artist.Id, artist.Name);
        await Settle(shell);
        if (shell.CurrentPage!.ListView == list) return;
        shell.CurrentPage!.ListView = list;
        await Settle(shell);
    }

    private static void OpenCard(ShellViewModel shell, int section, int card)
    {
        var page = Assert.IsType<ArtistPageViewModel>(shell.CurrentPage);
        page.Releases[section].Rows.OfType<CardGridRow>().SelectMany(r => r.Cards).ElementAt(card).OpenCommand.Execute(null);
    }

    private static void Scroll(Window window, double y)
    {
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
        scroller.Offset = new Vector(0, y);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string dir, string name)
    {
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(600));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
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
