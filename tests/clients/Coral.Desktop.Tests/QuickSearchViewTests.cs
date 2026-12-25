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
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Quick search drawn with real music from the <c>coral</c> server: just opened with recent searches, results, an
/// album selected, loading, no results, error, long names, offline, the smallest window and the macOS and Windows
/// chrome, dark and light. Saves PNGs to CORAL_VIEW_OUT; returns at once without it or KIRUNA_SERVICE_CORAL_URL.
/// </summary>
[Collection(nameof(Snapshots))]
public class QuickSearchViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task QuickSearchDraws()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = await RealServer.SignIn();
        var root = Path.Combine(TestTemp.Root, "coral-quick-view", Guid.NewGuid().ToString("N"));
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root);
        var ui = await ViewShell.Create(api, name: "quick-view", preferences: new PreferencesStore(Path.Combine(root, "p")), downloads: store);
        var shell = ui.Shell;
        shell.Username = "real-server";
        var playlist = await MakePlaylist(api);
        await shell.LoadSidebar();
        var hybrid = await api.Search("hybrid", SearchType.All, 24);

        // Recent searches as opening from search would leave them (oldest first; each Add goes on top).
        var albums = hybrid.Albums.ToList();
        shell.RecentSearches.Clear();
        if (hybrid.Tracks.Count > 1) shell.RecentSearches.Add(RecentSearches.Track(hybrid.Tracks[1].Simple()));
        if (albums.Count > 1) shell.RecentSearches.Add(RecentSearches.Album(albums[1]));
        if (hybrid.Artists.Count > 0) shell.RecentSearches.Add(RecentSearches.Artist(hybrid.Artists[0].Id, hybrid.Artists[0].Name));
        if (albums.Count > 0) shell.RecentSearches.Add(RecentSearches.Album(albums[0]));

        async Task Shoot(MainWindow window, string t, string suffix)
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var q = new QuickSearchViewModel(shell);
            shell.Modal = q;
            await Save(window, $"{t}-{suffix}-open.png");
            await Find(q, "hybrid");
            await Save(window, $"{t}-{suffix}-results.png");
            shell.Modal = null;
        }

        try
        {
            var window = ui.Window();
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                await Save(window, $"{t}-sidebar-hint.png");

                var q = new QuickSearchViewModel(shell);
                shell.Modal = q;
                await Save(window, $"{t}-open-recent.png");

                await Find(q, "hybrid");
                await Save(window, $"{t}-results.png");
                // The end of the list: Artists, the user's playlist and Show all results.
                window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "List").ScrollToEnd();
                await Save(window, $"{t}-results-end.png");
                window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "List").ScrollToHome();

                q.Select(q.Rows.First(r => r.Kind == QuickKind.Album));
                await Save(window, $"{t}-album-selected.png");

                // Loading: the rows for "hy" stay, the spinner shows for the newer text.
                await Find(q, "hy");
                // The search for the newer text never starts here, so the spinner stays for the shot.
                QuickSearchViewModel.Debounce = TimeSpan.FromMinutes(5);
                q.Query = "hybrid m";
                await Pump(() => q.Loading, TimeSpan.FromSeconds(5));
                await Save(window, $"{t}-loading.png");
                QuickSearchViewModel.Debounce = TimeSpan.FromMilliseconds(150);

                await Find(q, "zzqx");
                await Save(window, $"{t}-no-results.png");

                // The error as an unreachable server shows it (the coral server always answers).
                q.Query = "hybrid";
                q.ShowFailure(null);
                await Save(window, $"{t}-error.png");

                await Find(q, "mix");
                await Save(window, $"{t}-long-names.png");
                q.Select(q.Rows[^1]);
                await Pump(() => false, TimeSpan.FromMilliseconds(200));
                window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "List").ScrollToEnd();
                await Save(window, $"{t}-long-names-end.png");
                shell.Modal = null;
            }

            // Offline, one album downloaded: the rest greys.
            var small = (await Task.WhenAll(albums.Take(4).Select(a => api.Album(a.Id)))).OrderBy(a => a.Tracks.Count).First();
            await store.Download(new DownloadItem(DownloadScope.Album, small.Id, small.Name, small.ArtistLine(), [small.Id], "original", null,
                small.Tracks.Select(x => new DownloadEntry(x)).ToList(), DateTimeOffset.Now));
            await Pump(() => store.State(DownloadScope.Album, small.Id) == DownloadState.Downloaded, TimeSpan.FromSeconds(120));
            Assert.Equal(DownloadState.Downloaded, store.State(DownloadScope.Album, small.Id));
            shell.Offline = true;
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                var q = new QuickSearchViewModel(shell);
                shell.Modal = q;
                await Find(q, "hybrid");
                await Save(window, $"{t}-offline.png");
                // Picking a greyed track: the panel closes and the toast says why.
                q.Pick(q.Rows.First(r => r.Kind == QuickKind.Track && store.Missing(r.Target)));
                await Save(window, $"{t}-offline-toast.png");
                shell.Toast = null;
                q = new QuickSearchViewModel(shell);
                shell.Modal = q;
                q.Query = "";
                await Save(window, $"{t}-offline-recent.png");
                shell.Modal = null;
            }
            shell.Offline = false;
            window.Close();

            // The smallest window: 768×640, with the icon rail.
            var small768 = ui.Window(768, 640);
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                await Shoot(small768, t, "768");
                var q = new QuickSearchViewModel(shell);
                shell.Modal = q;
                await Find(q, "mix");
                await Save(small768, $"{t}-768-long.png");
                shell.Modal = null;
            }
            small768.Close();

            // macOS and Windows chrome: the traffic lights' band and "⌘K"; the caption buttons and "Ctrl K".
            foreach (var mac in new[] { true, false })
            {
                Chrome.ForceMac = mac;
                Chrome.ForceWindows = !mac;
                var w = ui.Window();
                foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                {
                    app.RequestedThemeVariant = theme;
                    var t = theme == ThemeVariant.Light ? "light" : "dark";
                    shell.GoHomeCommand.Execute(null);
                    await Settle(shell);
                    await Save(w, $"{t}-{(mac ? "mac" : "windows")}-hint.png");
                    await Shoot(w, t, mac ? "mac" : "windows");
                }
                w.Close();
            }
        }
        finally
        {
            Chrome.ForceMac = false;
            Chrome.ForceWindows = false;
            shell.Modal = null;
            Motion.Override = null;
            app.RequestedThemeVariant = ThemeVariant.Dark;
            try { await api.DeletePlaylist(playlist); }
            catch (CoralApiException) { }
        }
    }

    /// <summary>A real playlist whose name has "hybrid", from the server's Hybrid Minds tracks.</summary>
    private static async Task<Guid> MakePlaylist(ICoralApi api)
    {
        var tracks = (await api.Search("hybrid minds", SearchType.Tracks, 8)).Tracks.Select(t => t.Id).ToList();
        var p = await api.CreatePlaylist("Hybrid Minds late night", tracks);
        return p.Id;
    }

    /// <summary>Types the text and waits for the server's answer.</summary>
    private static async Task Find(QuickSearchViewModel q, string text)
    {
        q.Query = text;
        await Pump(() => q.ShownFor == text && !q.Loading, TimeSpan.FromSeconds(20));
        Assert.Equal(text, q.ShownFor);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(1));
    }

    private static async Task Save(TopLevel window, string name)
    {
        Directory.CreateDirectory(Dir!);
        await Pump(() => false, TimeSpan.FromMilliseconds(1200));
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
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
