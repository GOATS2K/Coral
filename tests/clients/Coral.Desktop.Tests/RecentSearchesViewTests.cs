using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Recent searches on the real <c>coral</c> server: an album opened from real results heads the list; then the
/// list, a hovered row, a focused row, cleared, and offline, dark and light. Saves PNGs to CORAL_VIEW_OUT; returns at once without KIRUNA_SERVICE_CORAL_URL.
/// </summary>
[Collection(nameof(Snapshots))]
public class RecentSearchesViewTests
{
    [AvaloniaFact]
    public async Task RecentSearchesDraw()
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        var api = await RealServer.SignIn();
        var root = Path.Combine(TestTemp.Root, "coral-recent-view", Guid.NewGuid().ToString("N"));
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root);
        var ui = await ViewShell.Create(api, name: "recent-view", preferences: new PreferencesStore(Path.Combine(root, "p")), downloads: store);
        var shell = ui.Shell;
        var window = ui.Window();
        var app = Application.Current!;
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        try
        {
            var albums = (await api.AllAlbums()).Where(a => a.Artists.Count > 0 && a.Artworks is not null && a.ArtistLine() != "Various Artists")
                .DistinctBy(a => a.Artists[0].Id).Take(4).ToList();
            var a0 = await api.Album(albums[0].Id);
            var a2 = await api.Album(albums[2].Id);
            var t0 = a0.Tracks[Math.Min(1, a0.Tracks.Count - 1)];
            var t2 = a2.Tracks[0];
            var artist0 = albums[0].Artists[0];
            var artist1 = albums[3].Artists[0];
            shell.Username = "real-server";
            // Oldest first: each Add goes on top, as opening from search does.
            var items = new List<RecentSearch>
            {
                RecentSearches.Artist(artist1.Id, artist1.Name),
                RecentSearches.Track(t2),
                RecentSearches.Album(albums[1]),
                RecentSearches.Track(t0),
                RecentSearches.Artist(artist0.Id, artist0.Name),
                RecentSearches.Album(albums[0]),
            };

            var page = new SearchPageViewModel(shell);
            shell.Navigate(page);

            // The real flow first: search the server, open an album from the results, and it heads the list.
            page.Query = albums[2].Name;
            await Pump(() => page.Albums.Any(c => c.Title == albums[2].Name), TimeSpan.FromSeconds(20));
            page.Albums.First(c => c.Title == albums[2].Name).OpenCommand.Execute(null);
            Assert.Equal(albums[2].Id, shell.RecentSearches.Items[0].Id);
            Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            shell.GoBackCommand.Execute(null);
            page.Query = "";
            await Pump(() => page.ShowRecent, TimeSpan.FromSeconds(5));
            Assert.Equal(albums[2].Name, page.Recent[0].Title);

            void Fill()
            {
                shell.RecentSearches.Clear();
                foreach (var i in items) shell.RecentSearches.Add(i);
                page.RefreshRecent();
            }

            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                Fill();
                await Pump(() => false, TimeSpan.FromSeconds(2));
                await Save(window, dir, $"{t}-recent.png");

                // Hover the third row: the row fill and its ×.
                var row = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("recent")).ElementAt(2);
                var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                window.MouseMove(at);
                await Save(window, dir, $"{t}-recent-hover.png");
                window.MouseMove(new Point(2, 2));

                // Keyboard focus on the second row shows its × too.
                var focused = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("recent")).ElementAt(1);
                focused.Focus(Avalonia.Input.NavigationMethod.Tab);
                await Save(window, dir, $"{t}-recent-focus.png");
                window.Focus();

                page.ClearRecentCommand.Execute(null);
                await Save(window, dir, $"{t}-recent-none.png");
            }

            // Offline, with one album downloaded: the rest greys.
            app.RequestedThemeVariant = ThemeVariant.Dark;
            var small = a0;
            await store.Download(new DownloadItem(DownloadScope.Album, small.Id, small.Name, small.ArtistLine(), [small.Id], "original", null,
                small.Tracks.Select(x => new DownloadEntry(x)).ToList(), DateTimeOffset.Now));
            await Pump(() => store.State(DownloadScope.Album, small.Id) == DownloadState.Downloaded, TimeSpan.FromSeconds(120));
            Assert.Equal(DownloadState.Downloaded, store.State(DownloadScope.Album, small.Id));
            shell.Offline = true;
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                Fill();
                await Pump(() => false, TimeSpan.FromSeconds(1));
                await Save(window, dir, $"{t}-recent-offline.png");
            }
            shell.Offline = false;
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = ThemeVariant.Dark;
            Motion.Override = null;
        }
    }

    private static async Task Save(Window window, string? dir, string name)
    {
        if (dir is not { Length: > 0 }) return;
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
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
