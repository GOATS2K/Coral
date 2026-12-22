using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Every page in the tablet layout with real music, at 950×1530 (a FancyZones side zone) and 768×640 (the smallest
/// window), Windows chrome, dark: the check that nothing is cut off (#421). Needs KIRUNA_SERVICE_CORAL_URL and
/// CORAL_VIEW_OUT; CORAL_TABLET_THEME=light draws them light, CORAL_TABLET_WIDTHS=1440 draws other widths.
/// It prints every visible text or button that runs past the content's right edge.
/// </summary>
[Collection(nameof(Snapshots))]
public class TabletPagesViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    private sealed record Size(int Width, int Height);

    [AvaloniaFact]
    public async Task EveryPageInTheTabletLayout()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        Chrome.ForceWindows = true;
        var app = Application.Current!;
        var light = Environment.GetEnvironmentVariable("CORAL_TABLET_THEME") == "light";
        app.RequestedThemeVariant = light ? ThemeVariant.Light : ThemeVariant.Dark;
        var sizes = Environment.GetEnvironmentVariable("CORAL_TABLET_WIDTHS") is { Length: > 0 } w
            ? w.Split(',').Select(x => new Size(int.Parse(x), 1530)).ToList()
            : [new Size(950, 1530), new Size(768, 640)];
        var api = await RealServer.SignIn();
        var ui = await ViewShell.Create(api, name: "tablet-pages");
        var shell = ui.Shell;
        shell.Username = (await api.Me()).Username;
        var window = ui.Window(950, 1530);
        // What the test changes on the shared server, undone in finally.
        AlbumDto? album = null;
        Guid? playlistId = null;
        try
        {
            // An album with an artist, a playlist from its tracks, a favourite album and a queue.
            var albums = await api.Albums(20, 0);
            album = await api.Album(albums.Data.First(a => a.Artists.Count > 0).Id);
            var artist = album.Artists.First();
            await api.SetFavoriteAlbum(album.Id, true);
            await api.SetFavoriteTrack(album.Tracks[0].Id, true);
            var playlist = await api.CreatePlaylist("Late night drive", album.Tracks.Take(6).Select(t => t.Id).ToList());
            playlistId = playlist.Id;
            await shell.LoadSidebar();
            shell.Play(album.Tracks, 0, null);
            await Pump(() => shell.Player.Current is not null, TimeSpan.FromSeconds(10));
            var term = artist.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).First();

            var pages = new (string Name, Func<PageViewModel> Open)[]
            {
                ("home", () => new HomePageViewModel(shell)),
                ("albums", () => new AlbumsPageViewModel(shell)),
                ("artists", () => new ArtistsPageViewModel(shell)),
                ("album", () => new AlbumPageViewModel(shell, album.Id)),
                ("artist", () => new ArtistPageViewModel(shell, artist.Id, artist.Name)),
                ("discography", () => new DiscographyPageViewModel(shell, artist.Id, artist.Name)),
                ("playlists", () => new PlaylistsPageViewModel(shell)),
                ("playlist", () => new PlaylistPageViewModel(shell, playlist.Id, playlist.Name)),
                ("favourites", () => new FavouritesPageViewModel(shell)),
                ("recently-played", () => new RecentlyPlayedPageViewModel(shell)),
                ("tracks", () => new TracksPageViewModel(shell)),
                ("queue", () => new QueuePageViewModel(shell)),
                ("downloads", () => new DownloadsPageViewModel(shell)),
                ("settings", () => new SettingsPageViewModel(shell)),
                ("settings-account", () => new AccountPageViewModel(shell)),
                ("settings-sessions", () => new SessionsPageViewModel(shell)),
                ("settings-folders", () => new MusicFoldersPageViewModel(shell)),
                ("settings-analysis", () => new SoundAnalysisPageViewModel(shell)),
                ("settings-hidden", () => new HiddenTracksPageViewModel(shell)),
                ("settings-artist-names", () => new ArtistNamesPageViewModel(shell)),
            };
            foreach (var size in sizes)
            {
                window.Width = size.Width;
                window.Height = size.Height;
                var at = $"{size.Width}";
                foreach (var (name, open) in pages)
                {
                    shell.Navigate(open());
                    await Settle(shell);
                    await Save(window, $"{at}-{name}.png");
                }
                // Search with text, and its Top result.
                shell.SearchText = term;
                await Settle(shell);
                await Save(window, $"{at}-search.png");
                shell.SearchText = "";
                shell.OpenSearch();
                await Settle(shell);
                await Save(window, $"{at}-search-recent.png");

                // Up next over the album.
                shell.OpenAlbum(album.Id);
                await Settle(shell);
                shell.NowPlayingOpen = true;
                await Pump(() => false, TimeSpan.FromSeconds(1));
                await Save(window, $"{at}-up-next.png");
                shell.NowPlayingOpen = false;

                // A toast, a track's menu, the rail menu, the volume panel, dialogs.
                shell.ShowToast(new ToastViewModel(shell.AlbumArt(album.Id), $"Added to {playlist.Name}", () => Task.CompletedTask));
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Save(window, $"{at}-toast.png");
                shell.Toast = null;
                var row = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tr") && b.IsEffectivelyVisible);
                if (shell.MenuFor(row.Tag ?? row.DataContext) is { } menu)
                {
                    MenuHost.Show(row, menu, atPointer: false, underStart: true);
                    await Pump(() => false, TimeSpan.FromMilliseconds(600));
                    await Save(window, $"{at}-track-menu.png");
                    window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
                    await Pump(() => false, TimeSpan.FromMilliseconds(300));
                }
                window.FindControl<Button>("RailAccount")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Save(window, $"{at}-rail-menu.png");
                window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
                await Pump(() => false, TimeSpan.FromMilliseconds(300));
                var bar = window.GetVisualDescendants().OfType<PlayerBar>().First();
                if (bar.FindControl<Button>("VolumeButton") is { IsEffectivelyVisible: true } volume)
                {
                    volume.Flyout!.ShowAt(volume);
                    await Pump(() => false, TimeSpan.FromMilliseconds(600));
                    await Save(window, $"{at}-volume.png");
                    volume.Flyout.Hide();
                }
                shell.NewPlaylistCommand.Execute(null);
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                await Save(window, $"{at}-dialog-new-playlist.png");
                shell.Modal = null;
                shell.ShowTrackDetails(album.Tracks[0]);
                await Pump(() => false, TimeSpan.FromSeconds(1));
                await Save(window, $"{at}-dialog-track-details.png");
                shell.Modal = null;
                await Pump(() => false, TimeSpan.FromMilliseconds(300));
            }
            // Sign-in, at both sizes.
            shell.SignOut();
            shell.SignIn.Server = RealServer.Url!.ToString();
            foreach (var size in sizes)
            {
                window.Width = size.Width;
                window.Height = size.Height;
                await Pump(() => false, TimeSpan.FromSeconds(1));
                await Save(window, $"{size.Width}-signin.png");
            }
        }
        finally
        {
            window.Close();
            // Leave the server's Favourites and Playlists as they were.
            if (playlistId is { } id) await api.DeletePlaylist(id);
            if (album is not null)
            {
                await api.SetFavoriteAlbum(album.Id, album.Favorited);
                await api.SetFavoriteTrack(album.Tracks[0].Id, album.Tracks[0].Favorited);
            }
            Chrome.ForceWindows = false;
            Motion.Override = null;
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(1.5));
    }

    private static async Task Save(Window window, string name)
    {
        Directory.CreateDirectory(Dir!);
        await Pump(() => false, TimeSpan.FromMilliseconds(300));
        Overflow(window, name);
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
    }

    /// <summary>Prints visible texts and buttons in the content that end past its right edge (cut off).</summary>
    private static void Overflow(Window window, string name)
    {
        if (window.GetVisualDescendants().OfType<Panel>().FirstOrDefault(p => p.Name == "ContentArea") is not { IsEffectivelyVisible: true } content) return;
        var right = content.Bounds.Width;
        foreach (var c in content.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button && c.IsEffectivelyVisible))
        {
            // Rows that scroll sideways (Home's card rows) run past the edge on purpose.
            if (c.GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.Name != "Scroller")) continue;
            if (c.TranslatePoint(new Point(c.Bounds.Width, 0), content) is not { } p || p.X <= right + 0.5) continue;
            var text = c is TextBlock t ? t.Text : c.Name ?? c.GetType().Name;
            Console.WriteLine($"[overflow] {name}: {c.GetType().Name} '{text}' ends at {p.X:0} > {right:0}");
        }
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
