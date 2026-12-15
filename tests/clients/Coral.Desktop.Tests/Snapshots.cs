using Avalonia.Interactivity;
using Avalonia.Input;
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
    /// <summary>CORAL_SNAPSHOT_THEME=dark|light: one theme only (signed-in frames), when the host can't get through both.</summary>
    private static ThemeVariant[] Themes => Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_THEME") switch
    {
        "dark" => [ThemeVariant.Dark],
        "light" => [ThemeVariant.Light],
        _ => [ThemeVariant.Dark, ThemeVariant.Light],
    };
    private readonly List<string> _report = [];

    [AvaloniaFact]
    public async Task EveryScreen()
    {
        if (string.IsNullOrEmpty(Server) || Out.Length == 0) return;
        Directory.CreateDirectory(Out);
        // A crash in a background task aborts the test host without a word: keep what it was.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            File.WriteAllText(Path.Combine(Out, "crash.txt"), e.ExceptionObject.ToString());
        Motion.Override = true; // track changes swap at once, so each render is the settled screen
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
        // No sound card in a headless run: mpv's null output still plays (and advances the position) without one.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CORAL_MPV_AO"))) Environment.SetEnvironmentVariable("CORAL_MPV_AO", "null");
        using var engine = new MpvEngine();
        var (shell, player, _) = NewShell(engine);
        _ = player.Run();
        Coral.Desktop.Views.Chrome.ForceWindows = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_WINDOWS") == "1"; // before the window is made
        var window = Window(shell);
        // The boards draw a server on another computer (W7: Download shows only then).
        Coral.Desktop.Services.LocalServer.AssumeRemote = true;
        shell.SignIn.Server = Server;
        shell.SignIn.Username = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER") ?? "";
        shell.SignIn.Password = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD") ?? "";
        await shell.SignIn.SubmitCommand.ExecuteAsync(null);
        Assert.True(shell.IsSignedIn, shell.SignIn.Message);
        // The snapshot server has no playback hub: stop trying (SnapPlayOn uses an in-memory one).
        if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_NO_HUB") is { Length: > 0 }) await shell.PlayOn.Disconnect();

        await Settle(shell);
        var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
        var firstAlbum = home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson);

        foreach (var theme in Themes)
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
                // A track longer than the wait, so a server whose first album opens with a 2-second track still passes.
                (album.Tracks.FirstOrDefault(r => r.Track.DurationInSeconds > 20) ?? album.Tracks[0]).PlayCommand.Execute(null);
                await Pump(TimeSpan.FromSeconds(10), () => player.Position > 2);
                Assert.True(player.Position > 2, $"libmpv didn't play: {player.Error}");
                _report.Add($"playback: {player.Current!.Track.Title} at {player.Position:0.0}s of {player.Duration:0}s, paused={player.Paused}");
            }
            await Pump(TimeSpan.FromSeconds(1.5));
            Snap(window, $"{t}-02-album-playing");
            // CORAL_SNAPSHOT_ONLY=play-on: only the Play on frames (80–91), for a quick re-render.
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "play-on")
            {
                await SnapPlayOn(window, shell, player, firstAlbum, t);
                continue;
            }
            // CORAL_SNAPSHOT_ONLY=sign-out: sign out while playing and back in (98–99).
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "sign-out")
            {
                await SnapSignOutAndIn(window, shell, t);
                continue;
            }
            // CORAL_SNAPSHOT_ONLY=w7-location: Downloads › Location states (spec 8675823), frames 100–102.
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "download-location")
            {
                await SnapDownloadLocation(window, shell, firstAlbum,
                    home.Sections.SelectMany(c => c.Cards).Where(c => !c.IsPerson).Skip(1).First(), t);
                continue;
            }
            // CORAL_SNAPSHOT_ONLY=w19: Manage artists and the merge wizard (47–59).
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "artist-names")
            {
                await SnapArtistNames(window, shell, t);
                continue;
            }
            // CORAL_SNAPSHOT_ONLY=w12: only the player bar frames (95–96).
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "player-bar")
            {
                await SnapPlayerBar(window, shell, firstAlbum, t);
                continue;
            }

            // CORAL_SNAPSHOT_ONLY=inset: Up next open beside the caption buttons (CORAL_SNAPSHOT_WINDOWS=1 for Windows chrome).
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "inset")
            {
                shell.ToggleNowPlayingCommand.Execute(null);
                await Pump(TimeSpan.FromSeconds(1.5));
                Snap(window, $"{t}-98-up-next-inset{(Coral.Desktop.Views.Chrome.Windows ? "-windows" : "")}");
                shell.ToggleNowPlayingCommand.Execute(null);
                continue;
            }
            // CORAL_SNAPSHOT_ONLY=w15: card hover, keyboard focus, the playing release's card, and a card's ··· menu.
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "card-hover")
            {
                await SnapCardHover(window, shell, firstAlbum, t);
                continue;
            }
            // CORAL_SNAPSHOT_ONLY=w14: the artist page (card row gaps) and Discography, All then one type.
            // CORAL_SNAPSHOT_ARTIST picks an artist with several kinds of release.
            if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ONLY") == "discography")
            {
                await SnapDiscography(window, shell, album.Album!.Artists[0], t);
                continue;
            }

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
            await SnapMenus(window, shell, firstAlbum, t);
            await SnapSettings(window, shell, t);
            await SnapStates(window, shell, firstAlbum, t);
            await SnapDownloads(window, shell, firstAlbum, home.Sections.SelectMany(c => c.Cards).Where(c => !c.IsPerson).Skip(1).First(), t);
            await SnapPlayOn(window, shell, player, firstAlbum, t);
            await SnapPlayerBar(window, shell, firstAlbum, t);

            window.OpenMiniPlayer();
            await Pump(TimeSpan.FromSeconds(1.5));
            var mini = MiniOf(window);
            if (mini is not null) Snap(mini, $"{t}-08-mini-player");
            window.CloseMiniPlayer();
            await Pump(TimeSpan.FromSeconds(0.3));
        }

        // Nothing queued after the sign-out frames: Next has nowhere to go.
        if (player.Current is not null)
        {
            player.Next();
            await Pump(TimeSpan.FromSeconds(6), () => player.Position > 1);
            _report.Add($"next: {player.Current!.Track.Title} at {player.Position:0.0}s, error={player.Error ?? "none"}");
        }
        player.SetPaused(true);
        await Pump(TimeSpan.FromSeconds(0.5));
        File.WriteAllLines(Path.Combine(Out, "contrast.txt"), _report);
        await shell.PlayOn.Disconnect();
        window.Close();
    }

    /// <summary>
    /// Sign-out while a track plays (98, the sign-in screen), then signing in again (99): the bar shows nothing of the
    /// last session's listening (Windows QA, 189656f).
    /// </summary>
    /// <summary>
    /// Spec 8675823: a folder that isn't the default (Use default), an unavailable one (paused), and Change… to a folder
    /// Coral can't write. Everything happens in the store's scratch folder.
    /// </summary>
    private async Task SnapDownloadLocation(MainWindow window, ShellViewModel shell, CardViewModel firstAlbum, CardViewModel otherAlbum, string t)
    {
        var store = shell.Downloads;
        DownloadStore.LocationRetry = TimeSpan.FromMilliseconds(200);
        shell.SavePrefs(shell.Prefs with { NewDownloads = DownloadQuality.Original });
        async Task Download(CardViewModel card, bool wait)
        {
            card.OpenCommand.Execute(null);
            await Settle(shell);
            var album = (AlbumPageViewModel)shell.CurrentPage!;
            if (store.State(DownloadScope.Album, album.Id) == DownloadState.None) shell.DownloadAlbum(album.Album!);
            if (wait) await Pump(TimeSpan.FromSeconds(120), () => store.State(DownloadScope.Album, album.Id) == DownloadState.Downloaded);
        }
        await Download(firstAlbum, wait: true);
        shell.GoDownloadsCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-100-downloads-location-custom");

        // The drive goes away: a file where the folder was, so it can't be made again.
        var folder = store.Location;
        var away = folder + ".away";
        Directory.Move(folder, away);
        File.WriteAllText(folder, "");
        store.CheckLocation();
        await Download(otherAlbum, wait: false);
        shell.GoDownloadsCommand.Execute(null);
        await Settle(shell);
        await Pump(TimeSpan.FromSeconds(10), () => ((DownloadsPageViewModel)shell.CurrentPage!).Current is not null);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-101-downloads-location-missing");
        // Nothing queued: the notice still shows (Linux QA).
        foreach (var item in store.Downloading.ToList()) store.Stop(item.Key);
        store.CheckLocation();
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-101b-downloads-location-missing-idle");

        // Back, then Change… to a folder Coral can't write.
        File.Delete(folder);
        Directory.Move(away, folder);
        await Pump(TimeSpan.FromSeconds(120), () => store.LocationProblem is null && store.Downloading.Count == 0);
        var blocker = Path.Combine(Path.GetDirectoryName(folder)!, "read-only-" + t);
        File.WriteAllText(blocker, "");
        var page = (DownloadsPageViewModel)shell.CurrentPage!;
        page.ChangeLocation(Path.Combine(blocker, "Shared"));
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-102-downloads-location-unwritable");
        File.Delete(blocker);
        store.MoveTo(store.Location); // the next Change clears the line (it outlives the page)
        store.RemoveAll();
        await Pump(TimeSpan.FromSeconds(0.5));
    }

    private async Task SnapSignOutAndIn(MainWindow window, ShellViewModel shell, string t)
    {
        shell.SignOut();
        await Pump(TimeSpan.FromSeconds(1));
        Snap(window, $"{t}-98-signed-out");
        shell.SignIn.Server = Server!;
        shell.SignIn.Username = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER") ?? "";
        shell.SignIn.Password = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD") ?? "";
        await shell.SignIn.SubmitCommand.ExecuteAsync(null);
        Assert.True(shell.IsSignedIn, shell.SignIn.Message);
        if (Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_NO_HUB") is { Length: > 0 }) await shell.PlayOn.Disconnect();
        await Settle(shell);
        await Pump(TimeSpan.FromSeconds(1.5));
        Snap(window, $"{t}-99-signed-in-again");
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
        window.ShowSortMenu();
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-16-albums-sort-menu");
        CloseMenus(window);
        shell.CurrentPage!.ShowListCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(1.5));
        Snap(window, $"{t}-17-albums-list");
        shell.CurrentPage.ShowGridCommand.Execute(null);

        shell.OpenDiscography(artist.Id, artist.Name);
        await Settle(shell);
        Snap(window, $"{t}-18-discography");
    }

    /// <summary>W14: the artist page, then Discography with All and with its second type picked.</summary>
    private async Task SnapDiscography(MainWindow window, ShellViewModel shell, SimpleArtistDto fallback, string t)
    {
        var id = Guid.TryParse(Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ARTIST"), out var g) ? g : fallback.Id;
        shell.OpenArtist(id, fallback.Name);
        await Settle(shell);
        Snap(window, $"{t}-04-artist");
        var name = Assert.IsType<ArtistPageViewModel>(shell.CurrentPage).Name;
        shell.OpenDiscography(id, name);
        await Settle(shell);
        Snap(window, $"{t}-18-discography");
        var page = Assert.IsType<DiscographyPageViewModel>(shell.CurrentPage);
        if (page.Filters.Count < 3) return;
        page.Filters[2].PickCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(1.5));
        Snap(window, $"{t}-18b-discography-{page.Filters[2].Title.ToLowerInvariant().Replace(' ', '-')}");
    }

    /// <summary>W15: the album card hover states on Home (the first album is the one playing).</summary>
    private async Task SnapCardHover(MainWindow window, ShellViewModel shell, CardViewModel firstAlbum, string t)
    {
        shell.GoHomeCommand.Execute(null);
        await Settle(shell);
        await Pump(TimeSpan.FromSeconds(1.5)); // dominant colours load off the UI thread
        var cards = Buttons(window, "card").Where(b => b.DataContext is CardViewModel { HasHoverActions: true }).ToList();
        bool Playing(Button b) => ((CardViewModel)b.DataContext!).Title == firstAlbum.Title;
        var other = cards.FirstOrDefault(b => !Playing(b) && ((CardViewModel)b.DataContext!).Cover is not null) ?? cards.First(b => !Playing(b));
        var centre = other.TranslatePoint(new Point(other.Bounds.Width / 2, other.Bounds.Width / 2 + 40), window)!.Value;
        window.MouseMove(centre);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-99-card-hover");
        window.MouseMove(new Point(2, 2));
        var next = cards.First(b => !Playing(b) && b != other);
        next.Focus(NavigationMethod.Tab);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-99b-card-focus-and-playing");
        window.Focus();
        var more = next.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("cardMore"));
        more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, more));
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-99c-card-menu");
        CloseMenus(window);
    }

    /// <summary>W4 menus, the toast and the artist chooser; W5 playlist dialogs (never confirmed).</summary>
    private async Task SnapMenus(MainWindow window, ShellViewModel shell, CardViewModel firstAlbum, string t)
    {
        firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        var row = Buttons(window, "tr").Skip(2).First();
        OpenRowMenu(row); // rows have no ··· (README 1d0d0fc): Shift+F10, anchored under the row
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-20-track-menu");
        var addTo = window.GetVisualDescendants().OfType<MenuItem>().First(m => m.Header as string == "Add to playlist");
        addTo.IsSubMenuOpen = true;
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-21-track-menu-add-to-playlist");
        CloseMenus(window);

        var track = ((TrackRowViewModel)row.DataContext!).Target;
        shell.TrackMenu(track)[0].Pick!();
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-22-toast-playing-next");
        await shell.UndoToastCommand.ExecuteAsync(null);

        var album = (AlbumPageViewModel)shell.CurrentPage!;
        var albumMenu = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("more") && b.DataContext == album);
        albumMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, albumMenu));
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-23-album-menu");
        CloseMenus(window);

        shell.GoHomeCommand.Execute(null);
        await Settle(shell);
        var card = Buttons(window, "card").Skip(1).First();
        MenuHost.Show(card, shell.MenuFor(card.DataContext)!, atPointer: false);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-24-album-card-menu");
        CloseMenus(window);

        shell.GoArtistsCommand.Execute(null);
        await Settle(shell);
        var cell = Buttons(window, "cell").Skip(4).First();
        MenuHost.Show(cell, shell.MenuFor(cell.DataContext)!, atPointer: false);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-25-artist-menu");
        CloseMenus(window);

        shell.GoQueueCommand.Execute(null);
        await Settle(shell);
        if (Buttons(window, "tr").FirstOrDefault(b => b.DataContext is TrackRowViewModel { QueueId: not null }) is { } queueRow)
        {
            OpenRowMenu(queueRow);
            await Pump(TimeSpan.FromSeconds(0.6));
            Snap(window, $"{t}-26-queue-menu");
            CloseMenus(window);
        }

        // The album artist chooser: an album with two or more album artists.
        var albums = await shell.Api!.AllAlbums();
        if (albums.FirstOrDefault(a => a.Artists.Count >= 2 && a.Type != AlbumType.Compilation) is { } duo)
        {
            shell.OpenAlbum(duo.Id);
            await Settle(shell);
            ((AlbumPageViewModel)shell.CurrentPage!).OpenArtistCommand.Execute(null);
            await Pump(TimeSpan.FromSeconds(0.6));
            Snap(window, $"{t}-27-artist-chooser");
            shell.CloseModalCommand.Execute(null);
        }

        if (shell.Playlists.FirstOrDefault() is { } playlist)
        {
            shell.OpenSidebarPlaylistCommand.Execute(playlist);
            await Settle(shell);
            var header = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("more") && b.DataContext is PlaylistPageViewModel);
            header.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, header));
            await Pump(TimeSpan.FromSeconds(0.6));
            Snap(window, $"{t}-28-playlist-menu");
            CloseMenus(window);

            var menu = shell.PlaylistMenu(new PlaylistTarget(playlist.Playlist.Id, playlist.Name));
            menu[0].Pick!(); // Rename
            await Pump(TimeSpan.FromSeconds(1.5), () => shell.Modal is not null);
            await Pump(TimeSpan.FromSeconds(1));
            Snap(window, $"{t}-30-rename-playlist");
            shell.CloseModalCommand.Execute(null);
            menu[^1].Pick!(); // Delete: the confirmation only
            await Pump(TimeSpan.FromSeconds(0.6));
            Snap(window, $"{t}-31-delete-playlist");
            shell.CloseModalCommand.Execute(null);
        }

        shell.GoPlaylistsCommand.Execute(null);
        await Settle(shell);
        shell.NewPlaylistCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-29-new-playlist");
        shell.CloseModalCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.3));
    }

    /// <summary>
    /// W5 Settings and its pages, and the Playlists sort menu. Looks only: nothing here changes the server
    /// (Sound analysis' − and + write the shared config, so they're never pressed).
    /// </summary>
    private async Task SnapSettings(MainWindow window, ShellViewModel shell, string t)
    {
        shell.GoPlaylistsCommand.Execute(null);
        await Settle(shell);
        window.ShowSortMenu();
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-40-playlists-sort");
        CloseMenus(window);

        shell.GoSettingsCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-41-settings");
        window.GetVisualDescendants().OfType<SettingsView>().First().ShowQualityMenu();
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-42-streaming-quality");
        CloseMenus(window);

        shell.Navigate(new AccountPageViewModel(shell));
        await Settle(shell);
        Snap(window, $"{t}-43-account");
        shell.Navigate(new SessionsPageViewModel(shell));
        await Settle(shell);
        Snap(window, $"{t}-44-sessions");
        shell.Navigate(new MusicFoldersPageViewModel(shell));
        await Settle(shell);
        Snap(window, $"{t}-45-music-folders");
        shell.Navigate(new SoundAnalysisPageViewModel(shell));
        await Settle(shell);
        Snap(window, $"{t}-46-sound-analysis");
        await SnapArtistNames(window, shell, t);
    }

    /// <summary>
    /// Manage artists, with the board's suggestions put in place: the Settings row (47), the page (48; 48b with Show all
    /// and kept apart open; 48c with nothing to suggest), Merge (49), Make one artist (56), an artist's Merge with… (57),
    /// the merge wizard over the server's artists (58–58c; step 3 needs a server with the preview) and the toast (59).
    /// </summary>
    private async Task SnapArtistNames(MainWindow window, ShellViewModel shell, string t)
    {
        static NamedArtist A(string name, int releases) => new(Guid.NewGuid(), name, releases);
        static SpellingSuggestion Spelling(IReadOnlyList<NamedArtist> artists) => new("spelling:" + Guid.NewGuid(), artists, artists.Sum(a => a.ReleaseCount));
        var date = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var lside = new[] { A("L-Side", 3), A("L-Side", 1), A("L-side", 1) };
        var duo = new TogetherSuggestion("together:" + Guid.NewGuid(), "Pola & Bryson", 84, [A("Pola", 6), A("Bryson", 4)], A("Pola and Bryson", 1));
        var names = new ArtistNames(
            [
                Spelling(lside),
                Spelling([A("KAYTRANADA", 8), A("Kaytranada", 1)]),
                Spelling([A("Children of Zeus", 4), A("Children Of Zeus", 1)]),
                Spelling([A("Jay-Z", 4), A("JAY-Z", 1)]),
                Spelling([A("Ed:It", 1), A("Ed:it", 1), A("Ed: It", 1)]),
                Spelling([A("EPROM", 2), A("Eprom", 1)]),
            ],
            [
                duo,
                new TogetherSuggestion("together:" + Guid.NewGuid(), "Madlib & Freddie Gibbs", 32, [A("Madlib", 9), A("Freddie Gibbs", 3)], null),
                new TogetherSuggestion("together:" + Guid.NewGuid(), "Bop & Subwave", 30, [A("Bop", 5), A("Subwave", 2)], null),
                new TogetherSuggestion("together:" + Guid.NewGuid(), "Dogger & Mindstate", 20, [A("Dogger", 2), A("Mindstate", 1)], null),
            ],
            [
                new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.NeverSplit, "Chase & Status", ["Chase", "Status"], date),
                new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.Merge, "DJ Marky", ["Dj Marky"], date.AddMinutes(-1)),
                new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.Merge, "SCAR", ["Scar"], date.AddDays(-1)),
                .. Enumerable.Range(0, 4).Select(i => new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.Merge, $"Older {i}", ["older"], date.AddDays(-2 - i))),
                new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.KeptApart, "Kano", ["KANO"], date.AddDays(-1)),
            ]);

        shell.GoSettingsCommand.Execute(null);
        await Settle(shell);
        var settings = (SettingsPageViewModel)shell.CurrentPage!;
        settings.ArtistNames = names.Suggestions.ToString();
        settings.HasArtistNames = true;
        await Pump(TimeSpan.FromSeconds(0.3));
        Snap(window, $"{t}-47-settings-manage-artists");

        var page = new ArtistNamesPageViewModel(shell);
        shell.Navigate(page);
        await Settle(shell);
        page.Show(names with { Spellings = names.Spellings.Take(5).ToList(), Together = names.Together.Take(3).ToList() });
        page.Error = null; // a server without the merge API: its 404 is not what the board shows
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-48-manage-artists");
        page.ToggleKeptApartCommand.Execute(null);
        page.ToggleMergedCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.4));
        ScrollToEnd(window);
        Snap(window, $"{t}-48b-manage-artists-expanded");
        page.Show(new ArtistNames([], [], []));
        page.ToggleKeptApartCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-48c-manage-artists-empty");
        page.Show(names);

        shell.OpenMergeDialog(lside);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-49-merge-dialog");
        shell.Modal = null;
        page.MakeOne(duo);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-56-make-one-artist");
        shell.Modal = null;

        var wasAdmin = shell.IsAdmin;
        shell.IsAdmin = true;
        shell.GoArtistsCommand.Execute(null);
        await Settle(shell);
        var cell = window.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is ArtistCellViewModel && b.IsEffectivelyVisible);
        MenuHost.Show(cell, shell.MenuFor(cell.DataContext)!, atPointer: false);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-57-artist-menu-merge");
        CloseMenus(window);

        // The wizard over the server's artists: Merge with… on the first, a second ticked, then the server's preview.
        var target = (ArtistCellViewModel)cell.DataContext!;
        await shell.MergeWith(new ArtistTarget(target.Id!.Value, target.Name));
        if (shell.Modal is MergeWizardDialog wizard)
        {
            await wizard.Searched();
            if (wizard.Matches.FirstOrDefault(m => !m.Selected) is null)
            {
                wizard.Query = target.Name.Length > 2 ? target.Name[..2] : target.Name;
                await wizard.Searched();
            }
            if (wizard.Matches.FirstOrDefault(m => !m.Selected) is { } second) wizard.TickCommand.Execute(second);
            await Pump(TimeSpan.FromSeconds(0.5));
            Snap(window, $"{t}-58-merge-wizard-1");
            if (wizard.NextCommand.CanExecute(null))
            {
                await wizard.NextCommand.ExecuteAsync(null);
                await Pump(TimeSpan.FromSeconds(0.4));
                Snap(window, $"{t}-58b-merge-wizard-2");
                await wizard.NextCommand.ExecuteAsync(null);
                await Pump(TimeSpan.FromSeconds(0.6));
                Snap(window, $"{t}-58c-merge-wizard-3");
                _report.Add($"merge preview: {wizard.Lead} {wizard.Error}");
            }
        }
        shell.Modal = null;
        shell.IsAdmin = wasAdmin;

        shell.Navigate(page);
        await Settle(shell);
        page.Show(names with { Spellings = names.Spellings.Skip(1).ToList() });
        page.Error = null;
        shell.ShowToast(new ToastViewModel(null, "Merged into L-Side", () => Task.CompletedTask));
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-59-merged-toast");
        shell.Toast = null;
    }

    /// <summary>W6 states, forced on real pages (the server itself stays healthy).</summary>
    private async Task SnapStates(MainWindow window, ShellViewModel shell, CardViewModel firstAlbum, string t)
    {
        shell.GoHomeCommand.Execute(null);
        await Settle(shell);
        var home = (HomePageViewModel)shell.CurrentPage!;
        home.ShowLoading = true;
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-50-home-loading");
        home.ShowLoading = false;
        home.Error = "Couldn’t reach the server.";
        await Pump(TimeSpan.FromSeconds(0.3));
        Snap(window, $"{t}-51-home-error");
        home.Error = null;
        home.NoMusic = true;
        await Pump(TimeSpan.FromSeconds(0.3));
        Snap(window, $"{t}-52-home-no-music");
        home.NoMusic = false;

        shell.GoOffline();
        await Pump(TimeSpan.FromSeconds(0.3));
        Snap(window, $"{t}-53-offline");
        await shell.RetryOfflineCommand.ExecuteAsync(null);

        firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        shell.CurrentPage!.ShowLoading = true;
        await Pump(TimeSpan.FromSeconds(0.3));
        Snap(window, $"{t}-54-album-skeleton");
        shell.CurrentPage!.ShowLoading = false;

        shell.SearchText = "zqxjv";
        await Pump(TimeSpan.FromSeconds(0.5));
        await Settle(shell);
        await Pump(TimeSpan.FromSeconds(1));
        Snap(window, $"{t}-55-search-none");
        shell.SearchText = "";
    }

    /// <summary>
    /// W7: the quality dialog, the album downloading and downloaded, Downloads, Downloaded only (R83), and offline
    /// (Albums greyed, the downloaded album, one not downloaded, the Offline popover). Downloads into a scratch folder.
    /// </summary>
    private async Task SnapDownloads(MainWindow window, ShellViewModel shell, CardViewModel firstAlbum, CardViewModel otherAlbum, string t)
    {
        firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        var album = (AlbumPageViewModel)shell.CurrentPage!;
        shell.SavePrefs(shell.Prefs with { NewDownloads = DownloadQuality.Ask });
        shell.DownloadAlbum(album.Album!);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-60-download-quality");
        var dialog = (DownloadQualityDialog)shell.Modal!;
        if (shell.Downloads.State(DownloadScope.Album, album.Id) == DownloadState.None)
        {
            dialog.ConfirmCommand.Execute(null);
            await Pump(TimeSpan.FromSeconds(1.5));
            Snap(window, $"{t}-61-album-downloading");
            await Pump(TimeSpan.FromSeconds(120), () => shell.Downloads.State(DownloadScope.Album, album.Id) == DownloadState.Downloaded);
            _report.Add($"download: {album.Title} {shell.Downloads.State(DownloadScope.Album, album.Id)}, {shell.Downloads.BytesOnDisk} bytes");
        }
        else shell.Modal = null;
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-62-album-downloaded");

        shell.GoDownloadsCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-63-downloads");

        shell.GoAlbumsCommand.Execute(null);
        await Settle(shell);
        shell.CurrentPage!.DownloadedOnly = true;
        window.ShowSortMenu();
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-64-albums-downloaded-only");
        CloseMenus(window);
        shell.CurrentPage!.DownloadedOnly = false;

        // Downloaded only with nothing to show: no playlist is downloaded, nor the other album (only the first one is).
        shell.GoPlaylistsCommand.Execute(null);
        await Settle(shell);
        shell.CurrentPage!.DownloadedOnly = true;
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-72-playlists-nothing-downloaded");
        shell.CurrentPage!.DownloadedOnly = false;
        shell.SearchText = otherAlbum.Title;
        await Pump(TimeSpan.FromSeconds(0.5));
        await Settle(shell);
        shell.CurrentPage!.DownloadedOnly = true;
        await Pump(TimeSpan.FromSeconds(1));
        await Settle(shell);
        // The term's top result (its artist) is on this computer, so force the state, as SnapStates does (the flow
        // itself is in DownloadTests).
        var sp = (SearchPageViewModel)shell.CurrentPage!;
        if (sp.FilteredOut is null)
        {
            sp.Top = null;
            sp.FilteredOut = new FilterEmpty($"Nothing downloaded matches “{sp.Query}”", "Show everything");
            await Pump(TimeSpan.FromSeconds(0.3));
        }
        Snap(window, $"{t}-73-search-nothing-downloaded");
        shell.CurrentPage!.DownloadedOnly = false;
        shell.SearchText = "";
        shell.GoAlbumsCommand.Execute(null);
        await Settle(shell);

        FreshOffline(shell);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-65-offline-albums");
        FreshOffline(shell);
        firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-66-offline-album");
        FreshOffline(shell);
        otherAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        Snap(window, $"{t}-67-not-downloaded");
        ((AlbumPageViewModel)shell.CurrentPage!).PlayOrPauseCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-69-offline-toast");
        shell.Toast = null;
        var page = (AlbumPageViewModel)shell.CurrentPage!;
        shell.ShowNotDownloaded(new TrackTarget(page.Tracks[0].Track with
        {
            Title = "For Your Sampling Pleasure A. B. C. D. E. F. G. H. I. J. K. L. M. N. O. P. Q. R. S. T. U. V. W. X. Y. Z. (feat. Everyone)",
        }));
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-70-offline-toast-long-title");
        shell.ShowNotDownloaded(new TrackTarget(page.Tracks[0].Track with { Title = "Gimmie a Sec (feat. Danny Byrd, Calibre and Friends)" }));
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-71-offline-toast-two-lines");
        shell.Toast = null;
        FreshOffline(shell);
        await Pump(TimeSpan.FromSeconds(0.3));
        Assert.True(window.FindControl<Button>("OfflinePill")!.IsEffectivelyVisible);
        Assert.Contains("downloaded", ((AlbumPageViewModel)shell.CurrentPage!).Details);
        window.FindControl<Button>("OfflinePill")!.Flyout!.ShowAt(window.FindControl<Button>("OfflinePill")!);
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-68-offline-popover");
        window.FindControl<Button>("OfflinePill")!.Flyout!.Hide();
        await shell.RetryOfflineCommand.ExecuteAsync(null);
        await Pump(TimeSpan.FromSeconds(0.5));
    }

    /// <summary>
    /// W8 Play on, with an in-memory hub (other devices: Firefox on Windows, iPhone 17 Pro without volume, iPad Air
    /// offline): the menu here, playing on the iPhone (pill, artist line, menu, mini player), a transfer connecting,
    /// went offline, a failed transfer, nothing downloaded there, the menu alone, and Rename on Sessions. Ends playing
    /// here again.
    /// </summary>
    private async Task SnapPlayOn(MainWindow window, ShellViewModel shell, Player player, CardViewModel firstAlbum, string t)
    {
        firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        var me = shell.PlayOn.ThisDevice;
        var phone = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
        var browser = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
        var tablet = Guid.Parse("00000000-0000-0000-0000-0000000000a3");
        IReadOnlyList<PlaybackDeviceDto> Devices(Guid active) =>
        [
            FakeHubData.Device(me, "satellite", PlaybackDeviceKind.Desktop, active: active == me),
            FakeHubData.Device(browser, "Firefox on Windows", PlaybackDeviceKind.Web, active: active == browser),
            FakeHubData.Device(phone, "iPhone 17 Pro", PlaybackDeviceKind.Phone, active: active == phone, volume: false),
            FakeHubData.Device(tablet, "iPad Air", PlaybackDeviceKind.Tablet, online: false),
        ];
        var hub = new FakeHub { Snapshot = FakeHubData.Snapshot(Devices(me), FakeHubData.State(1, me, player.Current?.Id, true), FakeHubData.Queue(player.Queue)) };
        await shell.PlayOn.Connect(hub, me);
        await Pump(TimeSpan.FromSeconds(0.5));
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "PlayOnButton");

        button.Flyout!.ShowAt(button);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-80-play-on-menu");
        button.Flyout!.Hide();

        // The iPhone takes over at this track's position.
        var position = (int)(player.Position * 1000);
        var context = Player.Hub(player.Context);
        hub.Events!.Stop();
        hub.Events!.DevicesChanged(Devices(phone));
        // From this album, as the iPhone reports it: the album's rows and pill show it playing.
        hub.Events!.StateChanged(FakeHubData.State(2, phone, player.Current?.Id, true, position, context: context));
        await Pump(TimeSpan.FromSeconds(1.5));
        Assert.True(shell.PlayOn.IsElsewhere);
        // W8 ruling (2026-12-06): the artist line stays; the device shows only in the Play on pill.
        Assert.True(window.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "ArtistLinks").IsEffectivelyVisible);
        Snap(window, $"{t}-81-playing-on-iphone");
        button.Flyout!.ShowAt(button);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-82-play-on-menu-remote");
        await shell.PlayOn.PlayOn(browser);
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-83-play-on-connecting");
        button.Flyout!.Hide();

        window.OpenMiniPlayer();
        await Pump(TimeSpan.FromSeconds(1.5));
        if (MiniOf(window) is { } mini) Snap(mini, $"{t}-84-mini-player-playing-on-iphone");
        window.CloseMiniPlayer();
        await Pump(TimeSpan.FromSeconds(0.3));

        hub.Events!.TransferFailed(new TransferFailedDto(browser, TransferFailureReason.Timeout));
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-85-play-on-failed");
        hub.Events!.Problem(new PlaybackProblemDto(phone, null, PlaybackProblemReason.NotDownloaded, null));
        await Pump(TimeSpan.FromSeconds(0.4));
        Snap(window, $"{t}-86-nothing-downloaded-on-iphone");

        hub.Events!.DevicesChanged(Devices(Guid.Empty));
        hub.Events!.StateChanged(FakeHubData.State(3, null, player.Current?.Id, false, position + 20_000));
        await Pump(TimeSpan.FromSeconds(0.6));
        Assert.True(shell.Toast is { Sticky: true });
        Snap(window, $"{t}-87-iphone-went-offline");

        hub.Events!.DevicesChanged([FakeHubData.Device(me, "satellite", PlaybackDeviceKind.Desktop)]);
        await Pump(TimeSpan.FromSeconds(0.3));
        button.Flyout!.ShowAt(button);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-88-play-on-alone");
        button.Flyout!.Hide();

        // Play here: carries on where it stopped.
        shell.ToastPillCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(6), () => !player.Paused && player.Position > 1);
        Assert.False(player.Paused);

        shell.Navigate(new SessionsPageViewModel(shell));
        await Settle(shell);
        ((SessionsPageViewModel)shell.CurrentPage!).RenameCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-89-rename-this-computer");
        // README f6ca339: a failed rename keeps the dialog; the footnote becomes the error.
        ((RenameDeviceDialog)shell.Modal!).Error = RenameDeviceDialog.Failed;
        await Pump(TimeSpan.FromSeconds(0.3));
        Snap(window, $"{t}-89b-rename-failed");
        shell.CloseModalCommand.Execute(null);

        // W9: the audio engine didn't load. Play here starts nothing; the banner offers Play on…
        player.SetPaused(true);
        player.CanPlayHere = false;
        hub.Events!.DevicesChanged(Devices(Guid.Empty));
        await Pump(TimeSpan.FromSeconds(0.3));
        firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        var cantPlay = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
        cantPlay.PlayOrPauseCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.6));
        Assert.Equal("This computer can’t play audio", shell.Toast?.Text);
        Snap(window, $"{t}-90-cant-play-audio");
        shell.ToastPillCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-91-cant-play-menu");
        shell.Toast = null; // the banner's menu goes with it
        await Pump(TimeSpan.FromSeconds(0.3));
        // W11: the startup dialog over Home.
        shell.GoHomeCommand.Execute(null);
        await Settle(shell);
        shell.WarnIfNoAudio();
        await Pump(TimeSpan.FromSeconds(0.6));
        Assert.IsType<AudioEngineDialog>(shell.Modal);
        shell.CloseModalCommand.Execute(null);
        // The board's three cases, with Windows paths as drawn (4e7e4b2).
        AudioEngineFailure[] failures =
        [
            new(AudioEngineProblem.NotFound, "libmpv-2.dll", [@"C:\Program Files\Coral", AudioEngineFailure.SystemPath]),
            new(AudioEngineProblem.LoadFailed, "libmpv-2.dll", [], @"C:\Program Files\Coral\libmpv-2.dll", LoadFailureReason.WrongProcessor),
            new(AudioEngineProblem.StartFailed, "libmpv-2.dll", [], Detail: "unsupported parameter"),
        ];
        string[] names = ["92-libmpv-not-found", "92b-libmpv-load-failed", "92c-libmpv-start-failed"];
        for (var i = 0; i < failures.Length; i++)
        {
            shell.Modal = new AudioEngineDialog(failures[i], () => { });
            await Pump(TimeSpan.FromSeconds(0.6));
            Snap(window, $"{t}-{names[i]}");
            shell.CloseModalCommand.Execute(null);
        }
        // CORAL_SNAPSHOT_ALBUM=<id>: an album with a cover, for its header glow (the first album has none).
        if (Guid.TryParse(Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ALBUM"), out var glowAlbum))
        {
            shell.OpenAlbum(glowAlbum);
            await Settle(shell);
            await Pump(TimeSpan.FromSeconds(2));
            Snap(window, $"{t}-93-album-glow");
        }
        player.CanPlayHere = true;
        await shell.PlayOn.Disconnect();
    }

    /// <summary>
    /// W12: the player bar's ··· menu, opened above the bar (95), and Find similar tracks opening Now playing at More
    /// like this (96). Plays from CORAL_SNAPSHOT_ALBUM when set (the board's album), else from the first album on Home.
    /// </summary>
    private async Task SnapPlayerBar(MainWindow window, ShellViewModel shell, CardViewModel firstAlbum, string t)
    {
        if (Guid.TryParse(Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_ALBUM"), out var id))
            shell.OpenAlbum(id);
        else
            firstAlbum.OpenCommand.Execute(null);
        await Settle(shell);
        if (shell.CurrentPage is not AlbumPageViewModel album)
            throw new InvalidOperationException(
                $"The player bar frames play from an album: CORAL_SNAPSHOT_ALBUM ({id}) or Home's first card must open one on this server, not {shell.CurrentPage?.GetType().Name}.");
        (album.Tracks.FirstOrDefault(r => r.Track.Artists.Count > 1) ?? album.Tracks[0]).PlayCommand.Execute(null);
        await Pump(TimeSpan.FromSeconds(2));
        Assert.Equal($"Playing from {album.Title}", shell.NowPlaying.PlayingFromTip);
        var more = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MoreButton");
        more.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Pump(TimeSpan.FromSeconds(0.6));
        Snap(window, $"{t}-95-player-bar-menu");
        var similar = window.GetVisualDescendants().OfType<MenuItem>().First(m => m.Header as string == "Find similar tracks");
        CloseMenus(window);
        shell.PlayerBarMenu(shell.Player.Current!.Track)[0].Pick!();
        await Pump(TimeSpan.FromSeconds(1.5));
        Snap(window, $"{t}-96-find-similar");
        Assert.NotNull(similar);
        // The ∞ toggle off (text colour on the pill), then back on.
        var autoplay = shell.Player.Autoplay;
        shell.Player.Autoplay = false;
        await Pump(TimeSpan.FromSeconds(0.5));
        Snap(window, $"{t}-97-autoplay-off");
        shell.Player.Autoplay = autoplay;
        shell.NowPlayingOpen = false;
        await Pump(TimeSpan.FromSeconds(0.3));
    }

    /// <summary>The test server is reachable, so the 5s watch reconnects: each offline frame starts a fresh spell.</summary>
    private static void FreshOffline(ShellViewModel shell)
    {
        shell.Offline = false;
        shell.GoOffline();
    }

    private static IEnumerable<Button> Buttons(Window w, string cls) =>
        w.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains(cls) && b.IsEffectivelyVisible);

    private static void CloseMenus(Window w)
    {
        foreach (var m in w.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
        foreach (var layer in w.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.OverlayLayer>())
        foreach (var m in layer.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
    }

    private static MiniPlayerWindow? MiniOf(MainWindow w) =>
        typeof(MainWindow).GetField("_mini", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(w) as MiniPlayerWindow;

    /// <summary>The page's scroller (the tallest one) to its end.</summary>
    private static void ScrollToEnd(MainWindow w)
    {
        if (w.GetVisualDescendants().OfType<ScrollViewer>().Where(v => v.IsEffectivelyVisible).MaxBy(v => v.Extent.Height) is { } v)
            v.Offset = new Vector(0, Math.Max(0, v.Extent.Height - v.Viewport.Height));
    }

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
        var w = new MainWindow { DataContext = shell, Width = int.TryParse(Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_WIDTH"), out var sw) ? sw : 1440, Height = 900 };
        w.Show();
        return w;
    }

    /// <summary>What the Menu key or Shift+F10 does on a focused row.</summary>
    private static void OpenRowMenu(Button row) =>
        row.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = row });

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(TimeSpan.FromSeconds(10), () => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true });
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
        // After every frame: a test host killed part way (see the notes) still leaves the report so far.
        File.WriteAllLines(Path.Combine(Out, "contrast.txt"), _report);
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
