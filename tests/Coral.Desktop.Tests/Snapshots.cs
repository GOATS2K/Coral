using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

[assembly: AvaloniaTestApplication(typeof(Coral.Desktop.Tests.SnapshotApp))]

namespace Coral.Desktop.Tests;

public static class SnapshotApp
{
    /// <summary>The real App and styles, drawn by Skia without a screen.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}

/// <summary>The headless Avalonia session can't share the process with tests running in parallel.</summary>
[CollectionDefinition(nameof(Snapshots), DisableParallelization = true)]
public sealed class SnapshotsCollection;

/// <summary>
/// Renders every W1 screen against a running Coral server, in dark and light, with real libmpv playback, and
/// measures text contrast on the rendered pixels. Opt-in: set CORAL_SNAPSHOT_SERVER, CORAL_SNAPSHOT_USER,
/// CORAL_SNAPSHOT_PASSWORD and CORAL_SNAPSHOT_OUT (a folder for the PNGs and contrast.txt).
/// </summary>
[Collection(nameof(Snapshots))]
public class Snapshots
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_SERVER");
    private static readonly string Out = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_OUT") ?? "";
    private readonly List<string> _report = [];

    [AvaloniaFact]
    public async Task EveryW1Screen()
    {
        if (string.IsNullOrEmpty(Server) || Out.Length == 0) return;
        Directory.CreateDirectory(Out);
        var app = Application.Current!;

        // The sign-in form, before anyone is signed in.
        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            app.RequestedThemeVariant = theme;
            var (signIn, _, _) = NewShell(new FakeEngine());
            var w = Window(signIn);
            await Pump(TimeSpan.FromSeconds(1));
            Snap(w, $"{Name(theme)}-00-sign-in");
            w.Close();
        }

        app.RequestedThemeVariant = ThemeVariant.Dark;
        using var engine = new MpvEngine();
        var (shell, player, _) = NewShell(engine);
        _ = player.Run();
        var window = Window(shell);
        shell.SignIn.Server = Server;
        shell.SignIn.Username = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER") ?? "";
        shell.SignIn.Password = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD") ?? "";
        await shell.SignIn.SubmitCommand.ExecuteAsync(null);
        Assert.True(shell.IsSignedIn, shell.SignIn.Message);

        await Settle(shell);
        var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
        var firstAlbum = home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson);

        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
        {
            app.RequestedThemeVariant = theme;
            var t = Name(theme);
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            Snap(window, $"{t}-01-home{(player.Current is null ? "-nothing-playing" : "")}");

            firstAlbum.OpenCommand.Execute(null);
            await Settle(shell);
            var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            if (player.Current is null)
            {
                album.Tracks[0].PlayCommand.Execute(null);
                await Pump(TimeSpan.FromSeconds(10), () => player.Position > 2);
                Assert.True(player.Position > 2, $"libmpv didn't play: {player.Error}");
                _report.Add($"playback: {player.Current!.Track.Title} at {player.Position:0.0}s of {player.Duration:0}s, paused={player.Paused}");
            }
            await Pump(TimeSpan.FromSeconds(1.5));
            Snap(window, $"{t}-02-album-playing");

            shell.ToggleNowPlayingCommand.Execute(null);
            await Pump(TimeSpan.FromSeconds(1.5));
            Snap(window, $"{t}-03-now-playing");
            shell.ToggleNowPlayingCommand.Execute(null);

            var artist = album.Album!.Artists[0];
            shell.OpenArtist(artist.Id, artist.Name);
            await Settle(shell);
            Snap(window, $"{t}-04-artist");

            shell.SearchText = artist.Name.Split(' ')[0];
            await Pump(TimeSpan.FromSeconds(0.5));
            await Settle(shell);
            Snap(window, $"{t}-05-search");

            shell.GoPlaylistsCommand.Execute(null);
            await Settle(shell);
            Snap(window, $"{t}-06-playlists");

            shell.GoQueueCommand.Execute(null);
            await Settle(shell);
            Snap(window, $"{t}-07-queue");

            await SnapLibrary(window, shell, artist, t);

            window.OpenMiniPlayer();
            await Pump(TimeSpan.FromSeconds(1.5));
            var mini = MiniOf(window);
            if (mini is not null) Snap(mini, $"{t}-08-mini-player");
            window.CloseMiniPlayer();
            await Pump(TimeSpan.FromSeconds(0.3));
        }

        player.Next();
        await Pump(TimeSpan.FromSeconds(6), () => player.Position > 1);
        _report.Add($"next: {player.Current!.Track.Title} at {player.Position:0.0}s, error={player.Error ?? "none"}");
        player.SetPaused(true);
        await Pump(TimeSpan.FromSeconds(0.5));
        File.WriteAllLines(Path.Combine(Out, "contrast.txt"), _report);
        window.Close();
    }

    /// <summary>The W3 library pages: Playlist, Favourites (three tabs), Recently played, Tracks, Artists, Albums (grid, list, sort menu), Discography.</summary>
    private async Task SnapLibrary(MainWindow window, ShellViewModel shell, SimpleArtistDto artist, string t)
    {
        var playlist = shell.Playlists.FirstOrDefault();
        if (playlist is not null)
        {
            shell.OpenSidebarPlaylistCommand.Execute(playlist);
            await Settle(shell);
            Snap(window, $"{t}-10-playlist");
        }

        shell.GoFavouritesCommand.Execute(null);
        await Settle(shell);
        var fav = Assert.IsType<FavouritesPageViewModel>(shell.CurrentPage);
        foreach (var tab in Enum.GetValues<FavouritesTab>())
        {
            fav.Tab = tab;
            await Pump(TimeSpan.FromSeconds(1.5));
            Snap(window, $"{t}-11-favourites-{tab.ToString().ToLowerInvariant()}");
        }

        shell.GoRecentlyPlayedCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-12-recently-played");

        shell.GoTracksCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-13-tracks");

        shell.GoArtistsCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-14-artists");

        shell.GoAlbumsCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-15-albums-grid");
        var sort = window.FindControl<Button>("SortButton")!;
        sort.Flyout!.ShowAt(sort);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-16-albums-sort-menu");
        sort.Flyout.Hide();
        shell.CurrentPage!.ShowListCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(1.5));
        Snap(window, $"{t}-17-albums-list");
        shell.CurrentPage.ShowGridCommand.Execute(null);

        shell.OpenDiscography(artist.Id, artist.Name);
        await Settle(shell);
        Snap(window, $"{t}-18-discography");
    }

    private static MiniPlayerWindow? MiniOf(MainWindow w) =>
        typeof(MainWindow).GetField("_mini", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(w) as MiniPlayerWindow;

    private static string Name(ThemeVariant t) => t == ThemeVariant.Light ? "light" : "dark";

    private sealed record TestShell(ShellViewModel Shell, Player Player, Lighting Lighting);

    private static TestShell NewShell(IAudioEngine engine)
    {
        var lighting = new Lighting(Application.Current!);
        ShellViewModel? shell = null;
        var player = new Player(engine, () => shell?.Api);
        shell = new ShellViewModel(player, new SessionStore(Path.Combine(Out, "session", Guid.NewGuid().ToString("N"))), lighting);
        return new TestShell(shell, player, lighting);
    }

    private static MainWindow Window(ShellViewModel shell)
    {
        var w = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        w.Show();
        return w;
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(TimeSpan.FromSeconds(10), () => shell.CurrentPage is { IsLoading: false });
        await Pump(TimeSpan.FromSeconds(2)); // covers and cover colours
    }

    private static async Task Pump(TimeSpan max, Func<bool>? until = null)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until?.Invoke() == true) return;
            await Task.Delay(50);
        }
    }

    private void Snap(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame();
        if (frame is null) return;
        frame.Save(Path.Combine(Out, name + ".png"));
        Measure(window, frame, name);
    }

    /// <summary>
    /// For each visible TextBlock: the background is the most common colour in its box, the text colour the pixel
    /// that differs most from it; anything under 4.5:1 is reported.
    /// </summary>
    private void Measure(Window window, WriteableBitmap frame, string name)
    {
        using var fb = frame.Lock();
        var scale = fb.Size.Width / window.Bounds.Width;
        var pixels = new byte[fb.RowBytes * fb.Size.Height];
        System.Runtime.InteropServices.Marshal.Copy(fb.Address, pixels, 0, pixels.Length);
        var bgra = fb.Format == PixelFormat.Bgra8888;

        foreach (var tb in window.GetVisualDescendants().OfType<TextBlock>())
        {
            if (!tb.IsEffectivelyVisible || string.IsNullOrWhiteSpace(tb.Text) || tb.Bounds.Width < 4) continue;
            if (tb.TranslatePoint(new Point(0, 0), window) is not { } p) continue;
            var x0 = (int)(p.X * scale); var y0 = (int)(p.Y * scale);
            var x1 = Math.Min(fb.Size.Width, (int)((p.X + tb.Bounds.Width) * scale));
            var y1 = Math.Min(fb.Size.Height, (int)((p.Y + tb.Bounds.Height) * scale));
            if (x0 < 0 || y0 < 0 || x1 - x0 < 2 || y1 - y0 < 2) continue;

            var counts = new Dictionary<int, int>();
            var all = new List<Color>();
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = y * fb.RowBytes + x * 4;
                var c = bgra ? Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]) : Color.FromRgb(pixels[i], pixels[i + 1], pixels[i + 2]);
                all.Add(c);
                var key = (c.R >> 3) << 10 | (c.G >> 3) << 5 | c.B >> 3;
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
            var bgKey = counts.MaxBy(kv => kv.Value).Key;
            var bg = all.First(c => ((c.R >> 3) << 10 | (c.G >> 3) << 5 | c.B >> 3) == bgKey);
            var fg = all.MaxBy(c => CoverColors.Contrast(c, bg));
            var ratio = CoverColors.Contrast(fg, bg);
            if (ratio < 4.5)
                _report.Add($"{name}: “{Trim(tb.Text!)}” {ratio:0.00}:1 fg {fg} on {bg}");
        }
    }

    private static string Trim(string s) => s.Length > 40 ? s[..40] + "…" : s;
}
