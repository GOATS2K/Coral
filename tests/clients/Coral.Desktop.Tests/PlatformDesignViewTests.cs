using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The places where the desktop design follows its platform (#230), drawn by the real views with real music, dark and
/// light, cropped to each place. Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
/// </summary>
[Collection(nameof(Snapshots))]
public class PlatformDesignViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task PlatformScreensWithRealMusic()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "platform-real");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            var card = home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson);
            card.OpenCommand.Execute(null);
            await Settle(shell);
            var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            album.PlayOrPauseCommand.Execute(null);
            await Pump(() => shell.Player.Current is not null, TimeSpan.FromSeconds(10));
            await Pump(() => false, TimeSpan.FromSeconds(2));
            var cover = shell.Player.Current?.Track is { } now ? ModelExtensionsCover(shell) : null;

            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                await Pump(() => false, TimeSpan.FromMilliseconds(600));

                // Album header: the glass pills and circles, back and forward.
                card.OpenCommand.Execute(null);
                await Settle(shell);
                await Crop(window, $"{t}-album-header.png", new Rect(240, 0, 1200, 560));

                // Its ··· menu, under the button.
                var more = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("more") && b.IsEffectivelyVisible);
                MenuHost.Show(more, shell.MenuFor(shell.CurrentPage)!, atPointer: false);
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
                var at = more.TranslatePoint(default, window)!.Value;
                await Crop(window, $"{t}-album-menu.png", new Rect(at.X - 260, at.Y - 12, 340, 400));
                CloseMenus(window);

                // Player bar with Up next open, and the title tooltip.
                shell.NowPlayingOpen = true;
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Crop(window, $"{t}-player-bar.png", new Rect(0, 900 - 88, 1440, 88));
                await Crop(window, $"{t}-up-next-header.png", new Rect(1440 - 360, 0, 360, 200));
                var title = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "TitleButton");
                ToolTip.SetIsOpen(title, true);
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Crop(window, $"{t}-title-tooltip.png", new Rect(0, 900 - 160, 560, 160));
                ToolTip.SetIsOpen(title, false);
                shell.NowPlayingOpen = false;

                // Play on menu, alone.
                var playOn = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PlayOnButton");
                playOn.Flyout!.ShowAt(playOn);
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Crop(window, $"{t}-play-on-menu.png", new Rect(1440 - 640, 900 - 400, 640, 400));
                playOn.Flyout.Hide();

                // A toast with Undo, a banner with a button, a banner without.
                shell.ShowToast(new ToastViewModel(cover, "Added to queue", () => Task.CompletedTask));
                await Pump(() => false, TimeSpan.FromMilliseconds(400));
                await Crop(window, $"{t}-toast-undo.png", new Rect(240 + 300, 900 - 88 - 100, 600, 100));
                shell.ShowToast(new ToastViewModel(null, "saturn went offline", null)
                {
                    Icon = RemoteControl.Glyph(PlaybackDeviceKind.Desktop), Detail = "Continue here from where it stopped.", Pill = "Play here", Sticky = true,
                });
                await Pump(() => false, TimeSpan.FromMilliseconds(400));
                await Crop(window, $"{t}-banner-button.png", new Rect(240 + 240, 900 - 88 - 110, 720, 110));
                shell.ShowToast(new ToastViewModel(null, "Couldn’t play on saturn", null)
                {
                    Icon = RemoteControl.Glyph(PlaybackDeviceKind.Desktop), Detail = "It didn’t respond. Check that Coral is open there.", Sticky = true,
                });
                await Pump(() => false, TimeSpan.FromMilliseconds(400));
                await Crop(window, $"{t}-banner.png", new Rect(240 + 240, 900 - 88 - 110, 720, 110));
                shell.Toast = null;

                // Albums: the grid/list switch and sort in the top bar, and the grid.
                shell.GoAlbumsCommand.Execute(null);
                await Settle(shell);
                await Crop(window, $"{t}-albums.png", new Rect(240, 0, 1200, 560));

                // Library pages.
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                await Crop(window, $"{t}-home.png", new Rect(240, 0, 1200, 700));
                if (album.Album?.Artists.FirstOrDefault() is { } artist)
                {
                    shell.OpenArtist(artist.Id, artist.Name);
                    await Settle(shell);
                    await Crop(window, $"{t}-artist.png", new Rect(240, 0, 1200, 812));
                    await Open(shell, new DiscographyPageViewModel(shell, artist.Id, artist.Name));
                    await Crop(window, $"{t}-discography.png", new Rect(240, 0, 1200, 700));
                }
                await Open(shell, new QueuePageViewModel(shell));
                await Crop(window, $"{t}-queue.png", new Rect(240, 0, 1200, 560));
                shell.SearchText = album.Title.Split(' ')[0];
                await Settle(shell);
                await Crop(window, $"{t}-search.png", new Rect(240, 0, 1200, 812));
                shell.SearchText = "";
                shell.GoPlaylistsCommand.Execute(null);
                await Settle(shell);
                await Crop(window, $"{t}-playlists.png", new Rect(240, 0, 1200, 560));
                await Open(shell, new FavouritesPageViewModel(shell));
                await Crop(window, $"{t}-favourites.png", new Rect(240, 0, 1200, 560));
                await Open(shell, new RecentlyPlayedPageViewModel(shell));
                await Crop(window, $"{t}-recently-played.png", new Rect(240, 0, 1200, 560));
                await Open(shell, new SettingsPageViewModel(shell));
                await Crop(window, $"{t}-settings.png", new Rect(240, 0, 760, 812));
                await Open(shell, new MusicFoldersPageViewModel(shell));
                await Crop(window, $"{t}-music-folders.png", new Rect(240, 0, 760, 560));
                await Open(shell, new SoundAnalysisPageViewModel(shell));
                await Crop(window, $"{t}-sound-analysis.png", new Rect(240, 0, 760, 560));
                await Open(shell, new DownloadsPageViewModel(shell));
                await Crop(window, $"{t}-downloads.png", new Rect(240, 0, 760, 700));

                // The Up next panel, whole.
                shell.NowPlayingOpen = true;
                await Pump(() => false, TimeSpan.FromMilliseconds(800));
                await Crop(window, $"{t}-up-next.png", new Rect(1440 - 380, 0, 380, 812));
                shell.NowPlayingOpen = false;

                // The mini player.
                var mini = new MiniPlayerWindow(window) { DataContext = shell.NowPlaying };
                mini.Show();
                await Pump(() => false, TimeSpan.FromMilliseconds(800));
                await Crop(mini, $"{t}-mini-player.png", new Rect(0, 0, 320, 440));
                mini.Close();

                // New playlist: the focused field.
                shell.NewPlaylistCommand.Execute(null);
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                if (window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(b => b.Classes.Contains("field") && b.IsEffectivelyVisible) is { } field)
                {
                    field.Focus();
                    field.Text = "Late night";
                }
                await Pump(() => false, TimeSpan.FromMilliseconds(400));
                await CropDialog(window, $"{t}-new-playlist.png");
                shell.Modal = null;

                // Download quality: the chosen option.
                shell.Modal = new DownloadQualityDialog(album.Title, album.Album?.Tracks, shell.Downloads.Location, _ => { });
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await CropDialog(window, $"{t}-download-quality.png");
                shell.Modal = null;

                // Small pills and text buttons: Sessions, Hidden tracks, Manage artists.
                await Open(shell, new SessionsPageViewModel(shell));
                await Crop(window, $"{t}-sessions.png", new Rect(240, 0, 760, 520));
                await Open(shell, new HiddenTracksPageViewModel(shell));
                await Crop(window, $"{t}-hidden-tracks.png", new Rect(240, 0, 760, 520));
                var names = new ArtistNamesPageViewModel(shell);
                await Open(shell, names);
                await Crop(window, $"{t}-manage-artists.png", new Rect(240, 0, 760, 700));
                if (names.Together.Count > 0)
                {
                    names.Together[0].MergeCommand.Execute(null);
                    await Pump(() => false, TimeSpan.FromSeconds(1));
                    await CropDialog(window, $"{t}-make-one-artist.png");
                    shell.Modal = null;
                }
                var artists = (await ui.Api.Artists(2, 0)).Data;
                shell.OpenMergeDialog(artists.Take(2).Select(a => new NamedArtist(a.Id, a.Name, 3)).ToList());
                await Pump(() => false, TimeSpan.FromSeconds(1));
                await CropDialog(window, $"{t}-merge-dialog.png");
                shell.Modal = null;

                // A confirm dialog (button order).
                shell.Modal = new ConfirmDialog("Remove all downloads?", "This removes 1.2 GB of music from this computer.", "Remove all", () => Task.CompletedTask);
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
                await CropDialog(window, $"{t}-confirm.png");
                shell.Modal = null;
            }
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
        finally
        {
            ui.Player.ClearQueue();
            window.Close();
            Motion.Override = null;
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    /// <summary>States the real server can't show: no music, no playlists, sign-in, a page that fails.</summary>
    [AvaloniaFact]
    public async Task PlatformStatesWithFakeData()
    {
        if (Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = Make.Api();
        api.Album(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<AlbumDto>(new HttpRequestException("Couldn’t reach the server.")));
        var ui = await ViewShell.Create(api, name: "platform-fake");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                await Crop(window, $"{t}-home-no-music.png", new Rect(240, 0, 1200, 700));
                shell.GoPlaylistsCommand.Execute(null);
                await Settle(shell);
                await Crop(window, $"{t}-playlists-none.png", new Rect(240, 0, 1200, 560));
                shell.Navigate(new AlbumPageViewModel(shell, Guid.NewGuid()));
                await Settle(shell);
                await Crop(window, $"{t}-page-error.png", new Rect(240, 0, 1200, 400));
                var signedIn = shell.Api;
                shell.Api = null;
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Crop(window, $"{t}-sign-in.png", new Rect(0, 0, 1440, 900));
                shell.Api = signedIn;
            }
        }
        finally
        {
            window.Close();
            Motion.Override = null;
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    /// <summary>Windows chrome: the caption buttons and the confirm dialog's button order.</summary>
    [AvaloniaFact]
    public async Task WindowsChrome()
    {
        if (Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        Chrome.ForceWindows = true;
        var ui = await ViewShell.Create(name: "platform-windows");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
                await Crop(window, $"{t}-windows-captions.png", new Rect(1440 - 400, 0, 400, 100));
                shell.Modal = new ConfirmDialog("Delete Late night?", "Deletes Late night on every device. The tracks stay in your library.", "Delete playlist", () => Task.CompletedTask);
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
                await CropDialog(window, $"{t}-windows-confirm.png");
                shell.Modal = null;
            }
        }
        finally
        {
            window.Close();
            Chrome.ForceWindows = false;
            Motion.Override = null;
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    private static Uri? ModelExtensionsCover(ShellViewModel shell) => shell.NowPlaying.Cover;

    private static void CloseMenus(Window window)
    {
        foreach (var m in window.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
        if (TopLevel.GetTopLevel(window) is { } top)
            foreach (var m in top.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
    }

    private static async Task Open(ShellViewModel shell, PageViewModel page)
    {
        shell.Navigate(page);
        await Settle(shell);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(1));
    }

    /// <summary>The visible dialog with 40px around it.</summary>
    private static async Task CropDialog(Window window, string name)
    {
        await Pump(() => false, TimeSpan.FromMilliseconds(200));
        var dialog = window.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("dialog") && b.IsEffectivelyVisible);
        if (dialog?.TranslatePoint(default, window) is not { } p) return;
        await Crop(window, name, new Rect(p.X - 40, p.Y - 40, dialog.Bounds.Width + 80, dialog.Bounds.Height + 80));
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
