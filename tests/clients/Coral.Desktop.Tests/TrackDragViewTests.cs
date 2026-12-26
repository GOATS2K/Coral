using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Dragging tracks onto a playlist (#553), drawn by the real views on the real <c>coral</c> server, dark and light: one
/// track, several, the player bar's track, a long list, offline and the rail. Makes its own playlists and deletes them.
/// Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
/// </summary>
[Collection(nameof(Snapshots))]
public class TrackDragViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    private static readonly string[] Names =
    [
        "Late night rollers", "Sunday morning", "Running", "Deep and slow", "New finds", "Train rides", "Warm up", "Rainy days",
        "Kitchen", "Focus", "Old favourites", "Summer 2021", "Headphones only", "Closing tracks", "Road trip", "For Anna",
    ];

    [AvaloniaFact]
    public async Task DragStatesWithRealMusic()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = await RealServer.SignIn();
        var albums = (await api.Albums(24, 0)).Data;
        var firsts = new List<Guid>();
        foreach (var a in albums) firsts.Add((await api.Album(a.Id)).Tracks[0].Id);
        var made = new List<Guid>();
        for (var i = Names.Length - 1; i >= 0; i--)
            made.Add((await api.CreatePlaylist(Names[i], Enumerable.Range(0, 4).Select(k => firsts[(i * 3 + k) % firsts.Count]).ToList())).Id);
        var ui = await ViewShell.Create(api, name: "track-drag");
        var shell = ui.Shell;
        var window = ui.Window(1280, 800);
        try
        {
            var album = albums.First(a => a.Name.StartsWith("Untrue", StringComparison.Ordinal));
            shell.OpenAlbum(album.Id);
            await Pump(() => shell.CurrentPage is AlbumPageViewModel { IsLoading: false }, TimeSpan.FromSeconds(20));
            var rows = Rows(window);
            var tracks = rows.Select(r => r.Track).ToList();
            shell.Play(tracks, 2, new PlaybackContext(PlaybackContextKind.Album, album.Id));
            await Pump(() => false, TimeSpan.FromSeconds(3));
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Light ? "light" : "dark";
                await Shot("one", t, "Late night rollers", rows[3].Track.Title);
                await Shot("bar", t, "Sunday morning", rows[2].Track.Title);
                foreach (var r in rows.Skip(1).Take(4)) r.Picked = true;
                await Shot("several", t, "Late night rollers", "4 tracks");
                foreach (var r in rows) r.Picked = false;
                await Shot("long", t, "Kitchen", rows[3].Track.Title, scroll: 330);
                shell.DropOn(null, shell.DragOf(rows[3]));
                await Save(window, $"favourites-{t}.png");
                shell.Toast = null;
                shell.Offline = true;
                shell.ShowOfflinePlaylistChange();
                await Shot("offline", t, "Late night rollers", rows[3].Track.Title);
                shell.Offline = false;
                shell.Toast = null;
                window.Width = 1000;
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
                shell.RailPlaylistsOpen = true;
                await Shot("rail", t, "Sunday morning", rows[3].Track.Title);
                shell.RailPlaylistsOpen = false;
                window.Width = 1280;
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
            }

            async Task Shot(string name, string theme, string over, string text, double scroll = 0)
            {
                shell.Dragged = new DraggedTracks(text, shell.AlbumArt(album.Id), () => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
                var target = shell.Playlists.First(p => p.Name == over);
                target.IsDropTarget = !shell.Offline;
                await Pump(() => false, TimeSpan.FromMilliseconds(300));
                var row = window.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == target && b.IsEffectivelyVisible && b.Classes.Contains("pl"));
                row.FindAncestorOfType<ScrollViewer>()!.Offset = new Vector(0, scroll);
                await Pump(() => false, TimeSpan.FromMilliseconds(200));
                var at = row.TranslatePoint(new Point(100, 22), window)!.Value;
                var chip = window.FindControl<Border>("DragChip")!;
                Canvas.SetLeft(chip, at.X + 12);
                Canvas.SetTop(chip, at.Y + 12);
                await Save(window, $"{name}-{theme}.png");
                row.FindAncestorOfType<ScrollViewer>()!.Offset = default;
                target.IsDropTarget = false;
                shell.Dragged = null;
            }
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = ThemeVariant.Default;
            Motion.Override = null;
            foreach (var id in made) await api.DeletePlaylist(id);
        }
    }

    private static List<TrackRowViewModel> Rows(Visual root) => root.GetVisualDescendants().OfType<Button>()
        .Where(b => b.Classes.Contains("tr")).Select(b => b.DataContext).OfType<TrackRowViewModel>().ToList();

    private static async Task Save(TopLevel window, string name)
    {
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(Dir!);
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
