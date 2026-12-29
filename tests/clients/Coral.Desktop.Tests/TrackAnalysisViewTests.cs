using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Key, BPM and mood on desktop (plan 320) drawn by the real views, in dark and light: Settings › Key and BPM, the Key and
/// BPM columns on album and playlist rows (tag, estimated, no key, no BPM), the Key notation menu, the track menu's Track
/// details and the Track details dialog (full, estimated, nothing analysed). With CORAL_VIEW_OUT set, each frame is saved.
/// </summary>
[Collection(nameof(Snapshots))]
public class TrackAnalysisViewTests
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    internal static readonly Guid AlbumId = Guid.NewGuid();

    /// <summary>A tag key and BPM with every mood value; an estimated key and BPM; no key; no BPM; nothing analysed.</summary>
    internal static List<SimpleTrackDto> Tracks() =>
    [
        Make.Track("Lil Souljah (feat. Slay)", AlbumId, "Lenzman") with
        {
            TrackNumber = 1, Key = new TrackKeyDto { Camelot = "8A", Name = "A minor", Source = MusicalKeySource.Tag },
            Bpm = 174, BpmSource = BpmSource.Tag, Mood = new TrackMoodDto { Aggressive = 0.18, Relaxed = 0.64, Happy = 0.41 },
            Valence = 5.8, Energy = 6.6, Format = new AudioFormatDto { Codec = "flac", Bitrate = 935, SampleRate = 44100, BitDepth = 16, Channels = 2 },
        },
        Make.Track("Zusterliefde", AlbumId, "Lenzman") with
        {
            TrackNumber = 2, Key = new TrackKeyDto { Camelot = "3B", Name = "Db major", Source = MusicalKeySource.Estimated },
            Bpm = 173.6, BpmSource = BpmSource.Estimated, Mood = new TrackMoodDto { Aggressive = 0.07, Relaxed = 0.81, Happy = 0.55 },
        },
        Make.Track("Gimmie a Sec (feat. Danny Sanchez)", AlbumId, "Lenzman") with { TrackNumber = 3, Bpm = 172, BpmSource = BpmSource.Tag },
        Make.Track("Old Times' Sake", AlbumId, "Lenzman") with
        {
            TrackNumber = 4, Key = new TrackKeyDto { Camelot = "11A", Name = "F# minor", Source = MusicalKeySource.Tag },
        },
        Make.Track("Starlight Ballroom", AlbumId, "Lenzman") with { TrackNumber = 5 },
    ];

    [AvaloniaFact]
    public async Task TheKeyBpmAndMoodDesignDraws()
    {
        var app = Application.Current!;
        var before = app.RequestedThemeVariant;
        try
        {
            // Both only for pictures: drawing takes long.
            foreach (var theme in string.IsNullOrEmpty(Out) ? new[] { ThemeVariant.Dark } : [ThemeVariant.Dark, ThemeVariant.Light])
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
        var tracks = Tracks();
        var api = Make.Api(admin: true);
        api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = AlbumId, Name = "Earth Sounds", ReleaseYear = 2024, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [],
            Artists = [], Tracks = tracks,
        });
        api.TrackFileInfo(tracks[0].Id, Arg.Any<CancellationToken>()).Returns(new TrackFileInfoDto
        {
            FileName = "01 - Lenzman - Lil Souljah (feat. Slay).flac", SizeInBytes = 32_400_000, AudioMd5 = "9f2c4be1d07a6e35c8b1f4a29d3e7705",
            Folder = @"D:\Music\Lenzman - Earth Sounds (2024) [WEB FLAC]",
        });
        var playlist = Guid.NewGuid();
        api.Playlist(playlist, Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = playlist, Name = "Late night rollers", Description = "", TrackCount = tracks.Count, DurationInSeconds = tracks.Sum(t => t.DurationInSeconds),
            Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
        });
        api.RecommendationsForPlaylist(playlist, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));

        var view = await ViewShell.Create(api, name: "key-bpm-view");
        var shell = view.Shell;
        var window = view.Window();
        var info = shell.TrackInfo;
        try
        {
            // Settings: the Key and BPM group, off by default, then on with Traditional.
            var settings = new SettingsPageViewModel(shell);
            shell.Navigate(settings);
            await Pump(() => window.GetVisualDescendants().OfType<SettingsView>().Any() && !settings.IsLoading);
            foreach (var s in window.GetVisualDescendants().OfType<ScrollViewer>()) s.ScrollToEnd();
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Snap(window, $"settings-off-{theme}");
            // The switch rows: a click turns each on.
            var switches = window.GetVisualDescendants().OfType<ToggleButton>().Where(b => b.Classes.Contains("set")).ToList();
            Assert.Equal(["Show key", "Show BPM"], switches.Select(b => b.Content as string));
            Assert.All(switches, b => Assert.False(b.IsChecked));
            foreach (var b in switches) b.IsChecked = true;
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.True(info.ShowKey && info.ShowBpm);
            Snap(window, $"settings-on-{theme}");
            var notation = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "NotationButton");
            MenuHost.Show(notation, settings.NotationMenu(), atPointer: false, width: 220);
            await Pump(() => false, TimeSpan.FromMilliseconds(400));
            Snap(window, $"settings-notation-menu-{theme}");
            CloseMenus(window);

            // Album rows (numbered), Camelot then Traditional.
            shell.OpenAlbum(AlbumId);
            await Pump(() => shell.CurrentPage is AlbumPageViewModel { IsLoading: false });
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal(["8A", "≈ 3B", "", "11A", ""], KeyCells(window));
            Assert.Equal(["174 BPM", "≈ 174 BPM", "172 BPM", "", ""], BpmCells(window));
            Assert.Contains("Key 8A. 174 BPM. Actions: Shift+F10", RowDescriptions(window));
            Assert.Contains("Actions: Shift+F10", RowDescriptions(window));
            Snap(window, $"album-camelot-{theme}");
            info.Notation = KeyNotation.Traditional;
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            // Every row changed at once, and the key column widened.
            Assert.Equal(["A minor", "≈ Db major", "", "F# minor", ""], KeyCells(window));
            Assert.All(KeyBlocks(window), k => Assert.Equal(80, k.Bounds.Width));
            Snap(window, $"album-traditional-{theme}");
            info.Notation = KeyNotation.Camelot;
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Equal("Estimated key 3B", ToolTip.GetTip(KeyBlocks(window)[1]));

            // The key's tooltip after 500 ms of hover.
            var key = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "≈ 3B" && t.IsEffectivelyVisible);
            ToolTip.SetIsOpen(key, true);
            await Pump(() => false, TimeSpan.FromMilliseconds(400));
            Snap(window, $"album-key-tooltip-{theme}");
            ToolTip.SetIsOpen(key, false);

            // The track menu with Track details.
            var row = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == tracks[1].Title && t.IsEffectivelyVisible);
            MenuHost.Show(row, shell.TrackMenu(new TrackTarget(tracks[1])), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Snap(window, $"track-menu-{theme}");
            CloseMenus(window);

            // Playlist rows (with covers), Camelot.
            shell.OpenPlaylist(playlist, "Late night rollers");
            await Pump(() => shell.CurrentPage is PlaylistPageViewModel { IsLoading: false });
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal(["8A", "≈ 3B", "", "11A", ""], KeyCells(window));
            Snap(window, $"playlist-camelot-{theme}");

            // Track details: everything, estimated values with no valence or energy, and nothing analysed.
            foreach (var shot in new DetailsShot[] { new(tracks[0], "full"), new(tracks[1], "estimated"), new(tracks[4], "none") })
            {
                shell.ShowTrackDetails(shot.Track);
                await Pump(() => false, TimeSpan.FromMilliseconds(400));
                var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
                Assert.Contains("Track details", texts);
                Assert.Equal(shot.Name == "none", texts.Contains("Not analysed yet."));
                Assert.Equal(shot.Name == "estimated", texts.Contains("≈ Estimated by Coral."));
                Assert.Equal(shot.Name == "full", texts.Contains("01 - Lenzman - Lil Souljah (feat. Slay).flac"));
                Snap(window, $"details-{shot.Name}-{theme}");
                window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Mood").FindAncestorOfType<ScrollViewer>()!.ScrollToEnd();
                await Pump(() => false, TimeSpan.FromMilliseconds(200));
                Snap(window, $"details-{shot.Name}-file-{theme}");
                shell.CloseModalCommand.Execute(null);
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static List<TextBlock> KeyBlocks(Window w) => w.GetVisualDescendants().OfType<TrackCells>().Where(c => c.IsEffectivelyVisible)
        .Select(c => c.GetVisualDescendants().OfType<TextBlock>().First()).ToList();

    private static List<string> KeyCells(Window w) => KeyBlocks(w).Select(t => t.Text ?? "").ToList();

    private static List<string> BpmCells(Window w) => w.GetVisualDescendants().OfType<TrackCells>().Where(c => c.IsEffectivelyVisible)
        .Select(c => c.GetVisualDescendants().OfType<TextBlock>().Last().Text ?? "").ToList();

    private static List<string?> RowDescriptions(Window w) => w.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr"))
        .Select(Avalonia.Automation.AutomationProperties.GetHelpText).ToList();

    private sealed record DetailsShot(SimpleTrackDto Track, string Name);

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
