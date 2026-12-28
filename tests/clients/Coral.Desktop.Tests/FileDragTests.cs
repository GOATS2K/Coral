using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Dragging tracks into other apps, with the mouse on the real views; the files go to a list in place of the system's drag.</summary>
[Collection(nameof(Snapshots))]
public class FileDragTests : IDisposable
{
    private static readonly Point Outside = new(-40, 300);
    private readonly ICoralApi _api = Make.Api(admin: true);
    private readonly string _folder = TestTemp.Dir("coral-file-drag").FullName;
    private readonly PlaylistDto _playlist;
    private readonly List<IReadOnlyList<string>> _dragged = [];

    public FileDragTests()
    {
        _api.Base.Returns(new Uri("http://127.0.0.1:5036/")); // a Coral server on this computer
        var tracks = Enumerable.Range(1, 4).Select(i => Make.Track($"Track {i}")).ToList();
        foreach (var t in tracks)
        {
            File.WriteAllText(PathOf(t.Title), "");
            _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).Returns(new TrackFileDto { Path = PathOf(t.Title) });
        }
        _playlist = new PlaylistDto
        {
            Id = Guid.NewGuid(), Name = "Set", Description = "", TrackCount = 2, DurationInSeconds = 1, Artworks = [],
            CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = tracks.Take(2).Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
        };
        _api.Playlist(_playlist.Id, Arg.Any<CancellationToken>()).Returns(_playlist);
        _api.RecommendationsForPlaylist(_playlist.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(tracks.Skip(2).ToList()));
        _api.Playlists(Arg.Any<CancellationToken>()).Returns([new PlaylistSummaryDto
        {
            Id = _playlist.Id, Name = "Set", Description = "", TrackCount = 2, DurationInSeconds = 1, Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
        }]);
        _api.AddToPlaylist(_playlist.Id, Arg.Do<IReadOnlyList<Guid>>(ids => _added.Add(string.Join(", ", ids.Select(id => tracks.First(t => t.Id == id).Title)))), Arg.Any<CancellationToken>()).Returns(_playlist);
        FileDrag.Override = _dragged.Add;
    }

    /// <summary>What each add to the playlist sent.</summary>
    private readonly List<string> _added = [];

    public void Dispose() => FileDrag.Override = null;

    private string PathOf(string title) => Path.Combine(_folder, $"{title} #1 100%.flac");

    private sealed record Ui(ShellViewModel Shell, MainWindow Window)
    {
        public Button Row(string title) => Window.GetVisualDescendants().OfType<Button>()
            .First(b => b.Classes.Contains("tr") && b.DataContext is TrackRowViewModel r && r.Title == title);

        public Point At(string title)
        {
            var row = Row(title);
            row.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            return row.TranslatePoint(new Point(200, row.Bounds.Height / 2), Window)!.Value;
        }

        public void Down(Point at, RawInputModifiers keys = RawInputModifiers.None) => Window.MouseDown(at, MouseButton.Left, keys);
        public void Move(Point to) => Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        public void Up(Point at, RawInputModifiers keys = RawInputModifiers.None) => Window.MouseUp(at, MouseButton.Left, keys);
        public void Click(Point at, RawInputModifiers keys) { Down(at, keys); Up(at, keys); }
    }

    private async Task<Ui> Open()
    {
        var ui = await ViewShell.Create(_api, name: "file-drag");
        ui.Shell.IsAdmin = true;
        Assert.True(ui.Shell.CanShowFiles);
        var window = ui.Window();
        ui.Shell.OpenPlaylist(_playlist.Id, "Set");
        await Pump(() => window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tr")) >= 4);
        return new Ui(ui.Shell, window);
    }

    private static async Task Pump(Func<bool> done, int ms = 5000)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !done() && clock.ElapsedMilliseconds < ms;)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }
    }

    [AvaloniaFact]
    public async Task ARowGivesItsFileAndDoesNotPlay()
    {
        var ui = await Open();
        try
        {
            var at = ui.At("Track 3");
            ui.Down(at);
            ui.Move(at + new Point(3, 0));
            await Pump(() => false, 100);
            Assert.Empty(_dragged);
            ui.Move(at + new Point(20, 0));
            await Pump(() => _dragged.Count > 0);
            ui.Up(at);
            await Pump(() => false, 100);

            Assert.Equal([PathOf("Track 3")], Assert.Single(_dragged));
            Assert.Null(ui.Shell.Player.Current);

            // The next click plays as always
            ui.Click(ui.At("Track 3"), RawInputModifiers.None);
            await Pump(() => ui.Shell.Player.Current is not null);
            Assert.Equal("Track 3", ui.Shell.Player.Current?.Track.Title);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task APlaylistRowGivesItsFileOnlyOutsideTheWindowAndKeepsItsPlace()
    {
        var ui = await Open();
        try
        {
            var line = ui.Window.GetVisualDescendants().OfType<PlaylistView>().Single().FindControl<Border>("DropLine")!;
            var at = ui.At("Track 1");
            ui.Down(at);
            ui.Move(at + new Point(0, 40));
            await Pump(() => false, 100);
            Assert.Empty(_dragged);
            Assert.True(line.IsVisible);
            await DragOut(ui, at.WithX(-40)); // beside the list, where a gap is near

            Assert.Equal([PathOf("Track 1")], Assert.Single(_dragged));
            Assert.Null(ui.Shell.Player.Current);
            Assert.False(line.IsVisible);

            // The list isn't dragging any more: moving over it shows no line, and a click plays and moves nothing
            var second = ui.At("Track 2");
            ui.Window.MouseMove(second);
            Assert.False(line.IsVisible);
            ui.Click(second, RawInputModifiers.None);
            await Pump(() => ui.Shell.Player.Current is not null);
            Assert.Equal("Track 2", ui.Shell.Player.Current?.Track.Title);
            await _api.DidNotReceiveWithAnyArgs().MovePlaylistTrack(default, default, default, default);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AnUpNextRowGivesItsFileAndKeepsItsPlace()
    {
        var ui = await Open();
        try
        {
            ui.Shell.Player.Play(_playlist.Tracks.Select(t => new QueueItem(t.Track, null)).ToList(), 0);
            ui.Shell.NowPlayingOpen = true;
            var panel = ui.Window.GetVisualDescendants().OfType<NowPlayingPanel>().Single();
            Button? row = null;
            await Pump(() => (row = panel.FindControl<ItemsControl>("UpNextRows")!.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("tr"))) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
            var line = panel.FindControl<Border>("DropLine")!;
            var at = row!.TranslatePoint(new Point(100, 20), ui.Window)!.Value;
            ui.Down(at);
            ui.Move(at + new Point(0, 10));
            Assert.True(line.IsVisible);
            await DragOut(ui, at.WithX(ui.Window.Width + 40));

            Assert.Equal([PathOf("Track 2")], Assert.Single(_dragged));
            Assert.False(line.IsVisible);
            ui.Window.MouseMove(at);
            Assert.False(line.IsVisible);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    /// <summary>Out of the window; the system's drag takes the button's release, so Coral never sees it.</summary>
    private async Task DragOut(Ui ui, Point outside)
    {
        ui.Move(outside);
        await Pump(() => _dragged.Count > 0);
        await Pump(() => false, 100);
    }

    [AvaloniaFact]
    public async Task PickedRowsAllGoAndAPlainClickStillClearsThePick()
    {
        var ui = await Open();
        try
        {
            ui.Click(ui.At("Track 1"), RawInputModifiers.Shift);
            ui.Click(ui.At("Track 2"), RawInputModifiers.Shift);
            Assert.Equal(2, ui.Shell.PickedRows.Count);
            var at = ui.At("Track 2");
            ui.Down(at);
            ui.Move(at + new Point(0, 10));
            ui.Move(Outside);
            await Pump(() => _dragged.Count > 0);
            Assert.Equal([PathOf("Track 1"), PathOf("Track 2")], Assert.Single(_dragged));

            ui.Click(ui.At("Track 2"), RawInputModifiers.None);
            Assert.Empty(ui.Shell.PickedRows);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LettingGoBeforeTheFileIsThereDragsNothing()
    {
        var file = new TaskCompletionSource<TrackFileDto>();
        _api.TrackFile(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(file.Task);
        var ui = await Open();
        try
        {
            var at = ui.At("Track 3");
            ui.Down(at);
            ui.Move(at + new Point(20, 0));
            ui.Up(at + new Point(20, 0));
            file.SetResult(new TrackFileDto { Path = PathOf("Track 3") });
            await Pump(() => false, 200);
            Assert.Empty(_dragged);
            Assert.Null(ui.Shell.Player.Current);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AFileThatIsGoneSaysSo()
    {
        File.Delete(PathOf("Track 3"));
        var ui = await Open();
        try
        {
            var at = ui.At("Track 3");
            ui.Down(at);
            ui.Move(at + new Point(20, 0));
            await Pump(() => false, 150);
            Assert.Null(ui.Shell.Toast); // a playlist can still take the track
            ui.Move(at + new Point(30, 0));
            ui.Move(Outside);
            await Pump(() => ui.Shell.Toast is not null);
            ui.Up(Outside);
            Assert.Equal("Can’t find this file.", ui.Shell.Toast?.Line);
            Assert.Empty(_dragged);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ThePlayerBarsTrackGivesItsFile()
    {
        var ui = await Open();
        try
        {
            ui.Click(ui.At("Track 4"), RawInputModifiers.None);
            await Pump(() => ui.Shell.NowPlaying.HasTrack);
            var title = ui.Window.GetVisualDescendants().OfType<PlayerBar>().Single().FindControl<Button>("TitleButton")!;
            await Pump(() => title.Bounds.Width > 0);
            var page = ui.Shell.CurrentPage;
            var at = title.TranslatePoint(new Point(5, title.Bounds.Height / 2), ui.Window)!.Value;
            ui.Down(at);
            ui.Move(at + new Point(0, -20));
            await Pump(() => _dragged.Count > 0);
            ui.Up(at);
            Assert.Equal([PathOf("Track 4")], Assert.Single(_dragged));
            Assert.Same(page, ui.Shell.CurrentPage); // the title didn't open its album
        }
        finally
        {
            ui.Window.Close();
        }
    }

    private static Point Playlist(Ui ui)
    {
        var row = ui.Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("pl") && b.DataContext is SidebarPlaylist);
        return row.TranslatePoint(new Point(60, row.Bounds.Height / 2), ui.Window)!.Value;
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)] // its file is gone
    public async Task TheSameDragGivesAPlaylistTheTrack(bool file)
    {
        FileDrag.Override = null; // Avalonia's own drag, with the file in it
        if (!file) File.Delete(PathOf("Track 3"));
        var ui = await Open();
        try
        {
            var at = ui.At("Track 3");
            ui.Down(at);
            ui.Move(at + new Point(20, 0));
            await Pump(() => false, 150);
            ui.Move(Playlist(ui));
            await Pump(() => false, 50);
            Assert.Contains(ui.Shell.Playlists, p => p.IsDropTarget);
            ui.Up(Playlist(ui));
            await Pump(() => _added.Count > 0);
            Assert.Equal(["Track 3"], _added);
            Assert.Equal("Added to Set", ui.Shell.Toast?.Line);
            Assert.Null(ui.Shell.Dragged);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(0, 1)] // no file here: only the mark, for the playlists
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public async Task EveryDraggedItemIsAFile(int files, int items)
    {
        // macOS: Finder refuses the whole drag when one item is no file
        var ui = await Open();
        try
        {
            var data = new DataTransfer();
            for (var i = 1; i <= files; i++)
            {
                var file = await ui.Window.StorageProvider.TryGetFileFromPathAsync(new Uri(PathOf($"Track {i}")));
                data.Add(DataTransferItem.CreateFile(file!));
            }
            FileDrag.Mark(data);
            Assert.Equal(items, data.Items.Count);
            Assert.Equal(files, data.Items.Count(i => i.Formats.Contains(DataFormat.File)));
            Assert.Single(data.Items, i => i.Formats.Any(f => f.Identifier == "coral-tracks"));
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EscapeWithAMissingFileSaysNothing()
    {
        File.Delete(PathOf("Track 3"));
        var ui = await Open();
        try
        {
            var at = ui.At("Track 3");
            ui.Down(at);
            ui.Move(at + new Point(20, 0));
            await Pump(() => false, 150);
            ui.Move(at + new Point(30, 0));
            ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.LeftMouseButton);
            await Pump(() => false, 100);
            ui.Up(at);
            Assert.Null(ui.Shell.Toast);
            Assert.Null(ui.Shell.Dragged);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task APlaylistTakesTheTrackWhileItsFileIsLookedUpAndEscapeCancels()
    {
        var file = new TaskCompletionSource<TrackFileDto>();
        _api.TrackFile(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(file.Task);
        var ui = await Open();
        try
        {
            var at = ui.At("Track 3");
            ui.Down(at);
            ui.Move(at + new Point(20, 0));
            Assert.Equal("Track 3", ui.Shell.Dragged?.Text); // in the hand at once
            var chip = ui.Window.FindControl<Border>("DragChip")!;
            ui.Move(Outside);
            Assert.Equal(0, chip.Opacity);
            ui.Move(at);
            Assert.Equal(1, chip.Opacity);
            ui.Move(Playlist(ui));
            ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.LeftMouseButton);
            Assert.Null(ui.Shell.Dragged);
            ui.Up(Playlist(ui));
            await Pump(() => false, 50);
            Assert.Empty(_added);

            ui.Down(at);
            ui.Move(at + new Point(20, 0));
            ui.Move(Playlist(ui));
            ui.Up(Playlist(ui));
            await Pump(() => _added.Count > 0);
            Assert.Equal(["Track 3"], _added);
            Assert.Null(ui.Shell.Dragged);
            file.SetResult(new TrackFileDto { Path = PathOf("Track 3") });
            await Pump(() => false, 200);
            Assert.Empty(_dragged); // the late answer starts nothing
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task APlaylistTakesAllPickedTracksWhileTheirFilesAreLookedUp()
    {
        _api.TrackFile(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource<TrackFileDto>().Task);
        var ui = await Open();
        try
        {
            ui.Click(ui.At("Track 1"), RawInputModifiers.Shift);
            ui.Click(ui.At("Track 2"), RawInputModifiers.Shift);
            ui.Down(ui.At("Track 2"));
            ui.Move(Playlist(ui));
            Assert.Equal("2 tracks", ui.Shell.Dragged?.Text);
            ui.Up(Playlist(ui));
            await Pump(() => _added.Count > 0);
            Assert.Equal(["Track 1, Track 2"], _added);
            Assert.Equal(2, ui.Shell.PickedRows.Count);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FilesFromAnotherAppDoNothingOverAPlaylist()
    {
        var ui = await Open();
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText("a file"));
            var at = Playlist(ui);
            foreach (var step in new[] { Avalonia.Input.Raw.RawDragEventType.DragEnter, Avalonia.Input.Raw.RawDragEventType.DragOver, Avalonia.Input.Raw.RawDragEventType.Drop })
                ui.Window.DragDrop(at, step, data, DragDropEffects.Copy);
            await Pump(() => false, 50);
            Assert.DoesNotContain(ui.Shell.Playlists, p => p.IsDropTarget);
            Assert.Null(ui.Shell.Toast);
            Assert.Empty(_added);
        }
        finally
        {
            ui.Window.Close();
        }
    }
}
