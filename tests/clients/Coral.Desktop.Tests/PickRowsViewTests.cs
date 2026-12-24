using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Picking track rows (task 463), drawn by the real views over the fake API with made-up tracks: Ctrl/⌘-click and
/// Shift-click pick without playing, Ctrl/⌘+Space on a focused row, Esc clears, the pick's menu, Edit tags for the pick,
/// and Play next / Add to queue taking the first 500 tracks. With CORAL_VIEW_OUT set, each frame is saved.
/// </summary>
[Collection(nameof(Snapshots))]
public class PickRowsViewTests
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
    private static readonly Guid AlbumId = Guid.NewGuid();

    private static readonly List<SimpleTrackDto> Tracks =
    [
        .. new[] { "Paper Lantern", "Quiet Harbour", "Copper Field", "Slow Orbit", "Glass Meadow" }
            .Select((title, i) => Make.Track(title, AlbumId, "Test Artist") with { TrackNumber = i + 1 }),
    ];

    private static RawInputModifiers PickKey => ShellViewModel.PickModifier == KeyModifiers.Meta ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static ICoralApi Api(bool admin = true)
    {
        var api = Make.Api(admin);
        api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = AlbumId, Name = "Made Up Album", ReleaseYear = 2021, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [], Artists = [], Tracks = Tracks,
        });
        api.ReadTags(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(ci => Task.FromResult<IReadOnlyList<TrackTagsDto>>(
            ci.ArgAt<IReadOnlyList<Guid>>(0).Select((id, i) => new TrackTagsDto
            {
                TrackId = id, FileName = $"{i + 1:00}.flac", Folder = "Test Artist/Made Up Album", Format = "FLAC", Writable = true, HasCover = false,
                Stamp = $"stamp-{i}", AppData = [],
                Tags = [new TagValueDto { Key = "title", Value = Tracks.First(t => t.Id == id).Title, CoralOnly = false, Count = 1 }],
            }).ToList()));
        api.TagEditorSettings(Arg.Any<CancellationToken>()).Returns(new TagEditorSettingsDto
        {
            SaveTo = SaveTarget.Files, RecentRenameTemplates = [], RecentNameTemplates = [],
        });
        api.CoverTargets(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(new CoverTargetsDto { FolderOffered = false });
        api.PreviewCredits(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<CreditDto>>([new CreditDto { Name = "Test Artist", Role = "Main" }]));
        return api;
    }

    private sealed record Ui(ViewShell View, Window Window)
    {
        public ShellViewModel Shell => View.Shell;
        public AlbumPageViewModel Page => (AlbumPageViewModel)Shell.CurrentPage!;
        public List<Button> Rows => Window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr") && b.IsEffectivelyVisible).ToList();
        public bool[] Picked => Page.Tracks.Select(r => r.Picked).ToArray();
    }

    private static async Task<Ui> OpenAlbum(ICoralApi api, string name)
    {
        var view = await ViewShell.Create(api, name: name);
        var window = view.Window();
        view.Shell.OpenAlbum(AlbumId);
        var ui = new Ui(view, window);
        await Pump(() => view.Shell.CurrentPage is AlbumPageViewModel { IsLoading: false } && ui.Rows.Count == Tracks.Count);
        Assert.Equal(Tracks.Count, ui.Rows.Count);
        return ui;
    }

    private static Point Centre(Visual v, Window w) => v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), w)!.Value;

    private static async Task Click(Ui ui, int row, RawInputModifiers modifiers = RawInputModifiers.None, MouseButton button = MouseButton.Left)
    {
        var at = Centre(ui.Rows[row], ui.Window);
        ui.Window.MouseDown(at, button, modifiers);
        ui.Window.MouseUp(at, button, modifiers);
        await Pump(() => false, TimeSpan.FromMilliseconds(100));
    }

    [AvaloniaFact]
    public async Task CtrlClickAndShiftClickPickRowsWithoutPlaying()
    {
        var ui = await OpenAlbum(Api(), "pick-rows");
        try
        {
            await Click(ui, 0, PickKey);
            await Click(ui, 2, PickKey);
            Assert.Equal([true, false, true, false, false], ui.Picked);
            Assert.Null(ui.View.Player.Current);
            // The Pill fill, as web's .tr.selected.
            Assert.Contains("picked", ui.Rows[0].Classes);
            Assert.DoesNotContain("picked", ui.Rows[1].Classes);
            Assert.True(ui.Window.TryFindResource("Pill", ui.Window.ActualThemeVariant, out var pill));
            Assert.Equal(pill, ui.Rows[0].Background);
            Snap(ui.Window, "pick-ctrl");

            // Ctrl/⌘ again takes a row out.
            await Click(ui, 0, PickKey);
            Assert.Equal([false, false, true, false, false], ui.Picked);

            // Shift: the range from the last row Ctrl/⌘ picked, in place of the pick.
            await Click(ui, 1, PickKey);
            await Click(ui, 4, RawInputModifiers.Shift);
            Assert.Equal([false, true, true, true, true], ui.Picked);
            await Click(ui, 0, RawInputModifiers.Shift);
            Assert.Equal([true, true, false, false, false], ui.Picked);
            Assert.Null(ui.View.Player.Current);
            Snap(ui.Window, "pick-shift");

            // Ctrl/⌘+Space on the focused row adds it, and doesn't play or pause.
            ui.Rows[4].Focus(NavigationMethod.Tab);
            ui.Window.KeyPressQwerty(PhysicalKey.Space, PickKey);
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            Assert.Equal([true, true, false, false, true], ui.Picked);
            Assert.Null(ui.View.Player.Current);

            // Esc clears.
            ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            Assert.All(ui.Picked, Assert.False);
            Assert.DoesNotContain(ui.Rows, r => r.Classes.Contains("picked"));

            // A plain click clears the pick and plays, as before.
            await Click(ui, 0, PickKey);
            await Click(ui, 3);
            await Pump(() => ui.View.Player.Current is not null);
            Assert.Equal("Slow Orbit", ui.View.Player.Current?.Track.Title);
            Assert.All(ui.Picked, Assert.False);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheMenuOfARowInThePickIsThePicksMenu()
    {
        var ui = await OpenAlbum(Api(), "pick-menu");
        try
        {
            await Click(ui, 1, PickKey);
            await Click(ui, 3, RawInputModifiers.Shift);
            await Click(ui, 2, button: MouseButton.Right);
            await Pump(() => Items(ui.Window).Count > 0);
            Assert.Equal(["3 tracks"], Headers(ui.Window));
            Assert.Equal(["Play next", "Add to queue", "Add to playlist", "Edit tags"], Items(ui.Window));
            Snap(ui.Window, "pick-menu");
            CloseMenus(ui.Window);
            Assert.Equal([false, true, true, true, false], ui.Picked);

            // Not admin: no Edit tags.
            var user = await ViewShell.Create(Api(admin: false), name: "pick-menu-user");
            Assert.Equal(["3 tracks", "Play next", "Add to queue", "Add to playlist"],
                user.Shell.PickMenu(Tracks.Take(3).ToList()).Where(e => !e.IsSeparator).Select(e => e.Label));

            // A right-click outside the pick clears it and opens that row's own menu.
            await Click(ui, 0, button: MouseButton.Right);
            await Pump(() => Items(ui.Window).Contains("Start radio"));
            Assert.Empty(Headers(ui.Window));
            Assert.All(ui.Picked, Assert.False);
            CloseMenus(ui.Window);

            // One picked row has its own menu too.
            await Click(ui, 4, PickKey);
            await Click(ui, 4, button: MouseButton.Right);
            await Pump(() => Items(ui.Window).Contains("Start radio"));
            Assert.Empty(Headers(ui.Window));
            CloseMenus(ui.Window);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EditTagsOpensTheEditorWithThePickedTracks()
    {
        var api = Api();
        var ui = await OpenAlbum(api, "pick-edit-tags");
        try
        {
            await Click(ui, 3, PickKey);
            await Click(ui, 0, PickKey);
            await Click(ui, 0, button: MouseButton.Right);
            await Pump(() => Items(ui.Window).Contains("Edit tags"));
            MenuItem(ui.Window, "Edit tags").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            await Pump(() => ui.Shell.Modal is TagEditorDialog && ui.Window.GetVisualDescendants().OfType<TagEditorView>().Any());
            Assert.IsType<TagEditorDialog>(ui.Shell.Modal);
            // The picked tracks, in the list's order.
            await api.Received(1).ReadTags(Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { Tracks[0].Id, Tracks[3].Id })), Arg.Any<CancellationToken>());
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Contains("2 tracks", Texts(ui.Window));
            Snap(ui.Window, "pick-edit-tags");
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PlayNextAndAddToQueueTakeTheFirst500()
    {
        var view = await ViewShell.Create(Api(), name: "pick-cap");
        var shell = view.Shell;
        shell.Play([Tracks[0]], 0, null);
        await Pump(() => view.Player.Current is not null);
        var many = Enumerable.Range(1, 600).Select(i => Make.Track($"Made up {i}")).ToList();

        Pick(shell.PickMenu(many), "Add to queue");
        Assert.Equal(501, view.Player.Queue.Count);
        Assert.Equal("Made up 500", view.Player.Queue[^1].Track.Title);
        Assert.Equal("Added the first 500 tracks.", shell.Toast?.Line);
        // Undo takes them out again.
        Assert.True(shell.Toast?.HasUndo);
        await shell.Toast!.UndoAction!();
        Assert.Single(view.Player.Queue);

        Pick(shell.PickMenu(many), "Play next");
        Assert.Equal(501, view.Player.Queue.Count);
        Assert.Equal("Made up 1", view.Player.Queue[1].Track.Title);
        Assert.Equal("Added the first 500 tracks.", shell.Toast?.Line);

        // 500 or fewer: the usual toast.
        Pick(shell.PickMenu(many.Take(500).ToList()), "Add to queue");
        Assert.Equal("Added to queue", shell.Toast?.Line);
        Pick(shell.PickMenu(many.Take(2).ToList()), "Play next");
        Assert.Equal("Playing next", shell.Toast?.Line);
    }

    private static void Pick(IReadOnlyList<MenuEntry> menu, string label) => menu.Single(e => e.Label == label).Pick!();

    private static IEnumerable<Visual> MenuVisuals(Window w) =>
        w.GetVisualDescendants().OfType<OverlayLayer>().SelectMany(l => l.GetVisualDescendants()).Concat(w.GetVisualDescendants());

    private static List<string> Items(Window w) =>
        MenuVisuals(w).OfType<MenuItem>().Where(m => m.IsEffectivelyVisible && m.Header is string).Select(m => (string)m.Header!).Distinct().ToList();

    private static List<string> Headers(Window w) =>
        MenuVisuals(w).OfType<MenuHeader>().Where(h => h.IsEffectivelyVisible).Select(h => (string)h.Tag!).Distinct().ToList();

    private static MenuItem MenuItem(Window w, string label) => MenuVisuals(w).OfType<MenuItem>().First(m => m.Header as string == label);

    private static List<string> Texts(Window w) =>
        w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is not null).Select(t => t.Text!).ToList();

    private static void CloseMenus(Window w)
    {
        foreach (var m in MenuVisuals(w).OfType<ContextMenu>().ToList()) m.Close();
        Dispatcher.UIThread.RunJobs();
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
