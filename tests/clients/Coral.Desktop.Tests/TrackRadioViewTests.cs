using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// W21 on desktop (plan 120) drawn by the real views, in dark and light: the right-click menu with Start radio (and
/// greyed offline), the toasts and the "Playing from … radio" tooltip. With CORAL_VIEW_OUT set, each frame is saved as a
/// PNG to compare with the Ava*Radio* boards.
/// </summary>
[Collection(nameof(Snapshots))]
public class TrackRadioViewTests
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task TheRadioMenuToastsAndTooltipDraw()
    {
        var app = Application.Current!;
        var before = app.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Draw(theme == ThemeVariant.Dark ? "dark" : "light");
            }
        }
        finally
        {
            app.RequestedThemeVariant = before;
        }
    }

    private static async Task Draw(string theme)
    {
        var api = Make.Api();
        var id = Guid.NewGuid();
        var album = Guid.NewGuid();
        var tracks = new[] { "Lil Souljah (feat. Slay)", "Zusterliefde", "Gimmie a Sec (feat. Danny Sanchez)", "Old Times' Sake" }
            .Select(t => Make.Track(t, album, "Lenzman")).ToList();
        var seed = tracks[2];
        var radio = new List<SimpleTrackDto> { seed };
        radio.AddRange(Enumerable.Range(1, 6).Select(i => Make.Track($"Like {i}", artist: "Redeyes")));
        api.Playlist(id, Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = id, Name = "Late night rollers", Description = "", TrackCount = tracks.Count, DurationInSeconds = tracks.Sum(t => t.DurationInSeconds),
            Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
        });
        api.RecommendationsForPlaylist(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>([]));
        api.Me(Arg.Any<CancellationToken>()).Returns<Task<UserDto>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));

        var player = new Player(new FakeEngine(), () => api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-radio-view", Guid.NewGuid().ToString("N"))), new Coral.Desktop.Theme.Lighting(Application.Current!)) { Api = api };
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            shell.OpenPlaylist(id, "Late night rollers");
            await Pump(() => shell.CurrentPage is PlaylistPageViewModel { IsLoading: false });
            shell.Play(tracks, 0, new PlaybackContext(PlaybackContextKind.Playlist, id));
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            var row = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == seed.Title && t.IsEffectivelyVisible);

            // The right-click menu: Start radio after Add to queue.
            MenuHost.Show(row, shell.TrackMenu(new TrackTarget(seed)), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            var item = MenuItem(window, "Start radio");
            Assert.Equal(1, item.Opacity);
            Snap(window, $"radio-menu-{theme}");
            CloseMenus(window);

            // 404 and 503: the toast with the track's cover.
            api.RadioForTrack(seed.Id, Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));
            await shell.StartRadio(seed);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Contains(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "ToastPill" && c.IsEffectivelyVisible);
            Assert.Equal("No similar tracks yet", shell.Toast?.Line);
            Snap(window, $"radio-no-similar-{theme}");
            api.RadioForTrack(seed.Id, Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.ServiceUnavailable));
            await shell.StartRadio(seed);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal("Can’t start radio right now", shell.Toast?.Line);
            Snap(window, $"radio-unavailable-{theme}");

            // Offline: the entry greyed to .4, and its click says why.
            shell.Offline = true;
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            MenuHost.Show(row, shell.TrackMenu(new TrackTarget(seed)), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            item = MenuItem(window, "Start radio");
            Assert.Equal(0.4, item.Opacity, 3);
            Assert.True(item.IsEnabled);
            Snap(window, $"radio-menu-offline-{theme}");
            CloseMenus(window);
            await shell.StartRadio(seed);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal("You’re offline", shell.Toast?.Line);
            Snap(window, $"radio-offline-{theme}");
            shell.Offline = false;

            // A radio plays: the title's tooltip names it.
            api.RadioForTrack(seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(radio));
            await shell.StartRadio(seed);
            shell.Toast = null;
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            var title = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "TitleButton");
            Assert.Equal("Playing from Gimmie a Sec (feat. Danny Sanchez) radio", ToolTip.GetTip(title));
            ToolTip.SetIsOpen(title, true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Snap(window, $"radio-playing-from-{theme}");
            ToolTip.SetIsOpen(title, false);
        }
        finally
        {
            window.Close();
        }
    }

    private static MenuItem MenuItem(Window w, string label) =>
        w.GetVisualDescendants().OfType<OverlayLayer>().SelectMany(l => l.GetVisualDescendants()).Concat(w.GetVisualDescendants())
            .OfType<MenuItem>().First(m => m.Header as string == label);

    private static void CloseMenus(Window w)
    {
        foreach (var layer in w.GetVisualDescendants().OfType<OverlayLayer>())
        foreach (var m in layer.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
        foreach (var m in w.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
    }

    private static void Snap(Window window, string name)
    {
        if (string.IsNullOrEmpty(Out)) return;
        Directory.CreateDirectory(Out);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Save(Path.Combine(Out, name + ".png"));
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
