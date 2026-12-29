using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Dragging tracks onto a playlist in the sidebar (#553), with the mouse on the real window and Avalonia's own drag.</summary>
[Collection(nameof(Snapshots))]
public class TrackDragTests : IDisposable
{
    private readonly ICoralApi _api = Make.Api(admin: true);
    private readonly List<SimpleTrackDto> _tracks = Enumerable.Range(1, 5).Select(i => Make.Track($"Track {i}")).ToList();
    private readonly PlaylistDto _open;
    private readonly GonePlaylistTrackDto _gone;
    /// <summary>What each add sent: the playlist's name, then the titles.</summary>
    private readonly List<string> _adds = [];

    public TrackDragTests()
    {
        Motion.Override = true;
        _gone = new GonePlaylistTrackDto { Id = Guid.NewGuid(), TrackId = Guid.NewGuid(), Position = 2, Title = "Gone", Artist = "", DurationInSeconds = 1, AddedAt = DateTimeOffset.UnixEpoch, FileGone = true };
        _open = List("Set", _tracks.Take(2)) with { Gone = [_gone] };
        var lists = Enumerable.Range(0, 30).Select(i => List(i == 0 ? "Set" : $"List {i}", [])).ToList();
        lists[0] = lists[0] with { Id = _open.Id };
        _api.Playlists(Arg.Any<CancellationToken>()).Returns(lists.Select(p => new PlaylistSummaryDto
        {
            Id = p.Id, Name = p.Name, Description = "", TrackCount = 0, DurationInSeconds = 0, Artworks = [], CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt,
        }).ToList());
        foreach (var p in lists.Skip(1).Append(_open))
        {
            _api.Playlist(p.Id, Arg.Any<CancellationToken>()).Returns(p);
            _api.AddToPlaylist(p.Id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var added = call.Arg<IReadOnlyList<Guid>>().Select(id => _tracks.First(t => t.Id == id)).ToList();
                _adds.Add($"{p.Name}: {string.Join(", ", added.Select(t => t.Title))}");
                return List(p.Name, p.Tracks.Select(t => t.Track).Concat(added));
            });
        }
        _api.RecommendationsForPlaylist(_open.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(_tracks.Skip(2).ToList()));
    }

    public void Dispose() => Motion.Override = null;

    private static PlaylistDto List(string name, IEnumerable<SimpleTrackDto> tracks) => new()
    {
        Id = Guid.NewGuid(), Name = name, Description = "", TrackCount = tracks.Count(), DurationInSeconds = 1, Artworks = [],
        CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
        Tracks = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
    };

    private sealed record Ui(ShellViewModel Shell, MainWindow Window) : IDisposable
    {
        private Point _at;

        public Button Find(Func<Button, bool> match) => Window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && match(b));
        public Button Row(string title) => Find(b => b.Classes.Contains("tr") && b.DataContext is TrackRowViewModel r && r.Title == title);
        public Button Pinned(string name) => Find(b => b.Classes.Contains("pl") && Avalonia.Automation.AutomationProperties.GetName(b) == name);
        public SidebarPlaylist Playlist(string name) => Shell.Playlists.First(p => p.Name == name);
        public Point At(Control c, double x = 60) => c.TranslatePoint(new Point(Math.Min(x, c.Bounds.Width / 2), c.Bounds.Height / 2), Window)!.Value;

        public void Press(Control c, double x = 60) { _at = At(c, x); Window.MouseMove(_at); Window.MouseDown(_at, MouseButton.Left); }
        public async Task Move(Point to)
        {
            for (var i = 1; i <= 8; i++) Window.MouseMove(_at + (to - _at) * i / 8, RawInputModifiers.LeftMouseButton);
            _at = to;
            await Pump(() => false, 40);
        }
        /// <summary>A fast mouse: from a row out of the window, with nothing on the way.</summary>
        public async Task Jump(Point to) { Window.MouseMove(_at = to, RawInputModifiers.LeftMouseButton); await Pump(() => false, 40); }
        public async Task LetGo() { Window.MouseUp(_at, MouseButton.Left); await Pump(() => false, 100); }
        /// <summary>Through the page: straight up from the player bar the pointer passes the list's bottom edge, and the list scrolls.</summary>
        public async Task Drag(Control from, Control to) { Press(from, 200); await Jump(new Point(700, 300)); await Move(At(to)); await LetGo(); }
        public void Click(Control c, RawInputModifiers keys = RawInputModifiers.None) { var at = At(c, 200); Window.MouseDown(at, MouseButton.Left, keys); Window.MouseUp(at, MouseButton.Left, keys); }

        public void NothingInTheHand()
        {
            Assert.Null(Shell.Dragged);
            Assert.DoesNotContain(Shell.Playlists, p => p.IsDropTarget);
        }
        public void Dispose() => Window.Close();
    }

    private async Task<Ui> Open(int width = 1280, int height = 1000)
    {
        var ui = await ViewShell.Create(_api, name: "track-drag");
        // High enough that the first playlists are clear of the list's bottom edge: a pointer resting there scrolls it
        var window = ui.Window(width, height);
        ui.Shell.OpenPlaylist(_open.Id, "Set");
        await Pump(() => window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tr")) >= 6);
        return new Ui(ui.Shell, window);
    }

    private static async Task Pump(Func<bool> done, int ms = 5000)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !done() && clock.ElapsedMilliseconds < ms;)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(5);
        }
    }

    [AvaloniaFact]
    public async Task ARowGoesToThePlaylistWithUndoAndDoesNotPlay()
    {
        using var ui = await Open();
        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(ui.At(ui.Pinned("List 2")));
        Assert.Equal("Track 4", ui.Shell.Dragged?.Text);
        Assert.True(ui.Playlist("List 2").IsDropTarget);
        await ui.LetGo();

        Assert.Equal(["List 2: Track 4"], _adds);
        Assert.Equal("Added to List 2", ui.Shell.Toast?.Text);
        Assert.True(ui.Shell.Toast?.HasUndo);
        Assert.Null(ui.Shell.Player.Current);
        ui.NothingInTheHand();
        ui.Shell.UndoToastCommand.Execute(null);
        await Pump(() => false, 100);
        await _api.Received(1).RemoveFromPlaylist(ui.Playlist("List 2").Playlist.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        // The next click plays as always, also with a small movement
        var at = ui.At(ui.Row("Track 4"), 200);
        ui.Window.MouseDown(at, MouseButton.Left);
        ui.Window.MouseMove(at + new Point(5, 3), RawInputModifiers.LeftMouseButton);
        Assert.Null(ui.Shell.Dragged);
        ui.Window.MouseUp(at + new Point(5, 3), MouseButton.Left);
        await Pump(() => ui.Shell.Player.Current is not null);
        Assert.Equal("Track 4", ui.Shell.Player.Current?.Track.Title);
    }

    [AvaloniaFact]
    public async Task PickedRowsAllGoInListOrderAndAPlainClickStillClearsThePick()
    {
        using var ui = await Open();
        var pick = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        ui.Click(ui.Row("Track 2"), pick);
        await Pump(() => false, 50); // the focus scrolls the page
        ui.Click(ui.Row("Track 1"), pick);
        await Pump(() => false, 50);
        Assert.Equal(2, ui.Shell.PickedRows.Count);
        ui.Press(ui.Row("Track 2"), 200);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        Assert.Equal("2 tracks", ui.Shell.Dragged?.Text);
        await ui.LetGo();
        Assert.Equal(["List 1: Track 1, Track 2"], _adds);
        Assert.Equal(2, ui.Shell.PickedRows.Count);

        // The drag took the button's release: a right-click now still finds the pick, and its menu is the pick's
        var row = ui.At(ui.Row("Track 2"), 200);
        ui.Window.MouseDown(row, MouseButton.Right);
        ui.Window.MouseUp(row, MouseButton.Right);
        await Pump(() => MenuHost.IsOpen);
        Assert.Equal(2, ui.Shell.PickedRows.Count);
        Assert.Contains(ui.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "2 tracks");
        ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Pump(() => !MenuHost.IsOpen);
        Assert.Equal(2, ui.Shell.PickedRows.Count);

        ui.Click(ui.Row("Track 2"));
        Assert.Empty(ui.Shell.PickedRows);
    }

    [AvaloniaFact]
    public async Task APlaylistRowReachesTheSidebarAndStillChangesPlacesInItsList()
    {
        using var ui = await Open();
        var line = ui.Window.GetVisualDescendants().OfType<PlaylistView>().Single().FindControl<Border>("DropLine")!;
        ui.Press(ui.Row("Track 1"), 200);
        await ui.Move(ui.At(ui.Row("Track 2"), 200));
        Assert.True(line.IsVisible);
        Assert.Null(ui.Shell.Dragged);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        Assert.False(line.IsVisible);
        Assert.Equal("Track 1", ui.Shell.Dragged?.Text);
        await ui.LetGo();
        Assert.Equal(["List 1: Track 1"], _adds);
        await _api.DidNotReceiveWithAnyArgs().MovePlaylistTrack(default, default, default, default);

        ui.Press(ui.Row("Track 1"), 200);
        await ui.Move(ui.At(ui.Row("Track 2"), 200) + new Point(0, 15));
        await ui.LetGo();
        await _api.Received(1).MovePlaylistTrack(_open.Id, _open.Tracks[0].Id, 1, Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task APlaylistRowGoesByItsHandleTooAndTheQueuesHandleOnlyChangesPlaces()
    {
        using var ui = await Open();
        await Grab(ui.Row("Track 1"));
        Assert.Equal("Track 1", ui.Shell.Dragged?.Text);
        await ui.LetGo();
        Assert.Equal(["List 1: Track 1"], _adds);

        ui.Shell.Player.Play(_tracks.Select(t => new QueueItem(t, null)).ToList(), 0);
        ui.Shell.GoQueueCommand.Execute(null);
        await Pump(() => ui.Window.GetVisualDescendants().OfType<QueueView>().Any(q => q.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tr")) == 5));
        await Grab(ui.Row("Track 3"));
        Assert.Null(ui.Shell.Dragged);
        await ui.LetGo();
        Assert.Single(_adds);

        // The handle shows while the mouse is over the row
        async Task Grab(Button row)
        {
            ui.Window.MouseMove(ui.At(row, 200));
            await Pump(() => false, 50);
            var handle = row.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("handle"));
            Assert.True(handle.IsEffectivelyVisible);
            ui.Press(handle);
            await ui.Move(ui.At(ui.Pinned("List 1")));
        }
    }

    [AvaloniaFact]
    public async Task AGreyedRowNeverGoesToAPlaylistAndStillChangesPlaces()
    {
        using var ui = await Open();
        await ui.Drag(ui.Row("Gone"), ui.Pinned("List 1"));
        Assert.Empty(_adds);
        _api.ClearReceivedCalls();
        ui.Press(ui.Row("Gone"), 200);
        await ui.Move(ui.At(ui.Row("Track 1"), 200) - new Point(0, 15));
        await ui.LetGo();
        await _api.Received(1).MovePlaylistTrack(_open.Id, _gone.Id, 0, Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task ThePlayerBarAndUpNextGoToo()
    {
        using var ui = await Open();
        ui.Shell.Player.Play(_tracks.Select(t => new QueueItem(t, null)).ToList(), 0);
        ui.Shell.NowPlayingOpen = true;
        var panel = ui.Window.GetVisualDescendants().OfType<NowPlayingPanel>().Single();
        Button? next = null;
        await Pump(() => (next = panel.FindControl<ItemsControl>("UpNextRows")!.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("tr"))) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
        await ui.Drag(ui.Find(b => b.Name == "TitleButton"), ui.Pinned("List 1"));
        await ui.Drag(ui.Find(b => b.Name == "CoverButton"), ui.Pinned("List 2"));
        ui.Press(next!, 100);
        await ui.Move(new Point(700, 300));
        Assert.Null(ui.Shell.Dragged);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        await ui.LetGo();
        Assert.Equal(["List 1: Track 1", "List 2: Track 1", "List 1: Track 2"], _adds);
        Assert.Equal("Track 2", ui.Shell.NowPlaying.UpNext[0].Title);
        Assert.IsType<PlaylistPageViewModel>(ui.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task TheOpenPlaylistTakesTracksBetweenItsRowsAndAtTheEndElsewhere()
    {
        var places = new List<int?>();
        _api.AddToPlaylist(_open.Id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>(), Arg.Do<int?>(places.Add)).Returns(_open);
        using var ui = await Open();
        ui.Shell.Player.Play([new QueueItem(_tracks[4], null)], 0);
        await Pump(() => ui.Window.GetVisualDescendants().OfType<Button>().Any(b => b is { Name: "TitleButton", IsEffectivelyVisible: true, Bounds.Width: > 0 }));
        var view = ui.Window.GetVisualDescendants().OfType<PlaylistView>().Single();
        var line = view.FindControl<Border>("DropLine")!;

        // Above the middle of the second row
        ui.Press(ui.Find(b => b.Name == "TitleButton"));
        await ui.Jump(new Point(700, 300));
        await ui.Move(ui.At(ui.Row("Track 2"), 200) - new Point(0, 10));
        Assert.True(line.IsVisible);
        Assert.Equal(ui.Row("Track 2").TranslatePoint(default, view)!.Value.Y, line.TranslatePoint(new Point(0, 1), view)!.Value.Y, 1.0);
        await ui.LetGo();
        Assert.False(line.IsVisible);
        Assert.Equal("Added to Set", ui.Shell.Toast?.Text);

        // A suggestion over the page's title goes to the end, after the greyed row
        ui.Press(ui.Row("Track 3"), 200);
        await ui.Move(view.TranslatePoint(new Point(500, 60), ui.Window)!.Value);
        Assert.True(line.IsVisible);
        await ui.LetGo();
        Assert.Equal([1, 3], places);

        // Out to the sidebar and back: its own row isn't added again
        ui.Press(ui.Row("Track 1"), 200);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        await ui.Move(ui.At(ui.Row("Track 2"), 200));
        Assert.Equal("Track 1", ui.Shell.Dragged?.Text);
        Assert.False(line.IsVisible);
        await ui.LetGo();
        Assert.Equal(2, places.Count);
        ui.NothingInTheHand();
    }

    [AvaloniaFact]
    public async Task TheAlbumPagesCoverStartsNothing()
    {
        var album = Guid.NewGuid();
        _api.Album(album, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = album, Name = "Other", ReleaseYear = 2024, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [], Artists = [], Tracks = [Make.Track("Other track", album)],
        });
        using var ui = await Open();
        ui.Shell.Player.Play([new QueueItem(_tracks[0], null)], 0);
        ui.Shell.OpenAlbum(album);
        Button? cover = null;
        await Pump(() => (cover = ui.Window.GetVisualDescendants().OfType<AlbumView>().FirstOrDefault()?.FindControl<Button>("CoverButton")) is { IsEffectivelyVisible: true, Bounds.Width: > 0 });
        ui.Press(cover!);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        Assert.Null(ui.Shell.Dragged);
        await ui.LetGo();
        Assert.Empty(_adds);
    }

    [AvaloniaFact]
    public async Task EscapeOrLettingGoElsewhereChangesNothing()
    {
        using var ui = await Open();
        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(new Point(700, 60));
        Assert.NotNull(ui.Shell.Dragged);
        await ui.LetGo();
        ui.NothingInTheHand();

        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.LeftMouseButton);
        await Pump(() => false, 50);
        ui.NothingInTheHand();
        await ui.LetGo();
        Assert.Empty(_adds);
        Assert.Null(ui.Shell.Toast);
        Assert.Null(ui.Shell.Player.Current);
        Assert.False(DragDrop.GetAllowDrop(ui.Window));
    }

    [AvaloniaFact]
    public async Task FavouritesAndRecentlyPlayedSayWhyWhenTheTrackIsLetGoThere()
    {
        using var ui = await Open();
        foreach (var name in new[] { "Favourites", "Recently played" })
        {
            ui.Shell.Toast = null;
            ui.Press(ui.Row("Track 4"), 200);
            await ui.Move(ui.At(ui.Pinned(name)));
            Assert.Null(ui.Shell.Toast);
            Assert.Equal(.4, ui.Pinned(name).Opacity);
            await ui.LetGo();
            Assert.Equal("Tracks can only go to playlists.", ui.Shell.Toast?.Text);
        }
        Assert.Empty(_adds);
        Assert.IsType<PlaylistPageViewModel>(ui.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task OfflineNoPlaylistTakesTheTrackAndTheToastSaysWhy()
    {
        using var ui = await Open();
        ui.Shell.Offline = true;
        await Pump(() => false, 50);
        ui.Press(ui.Row("Track 1"), 200);
        await ui.Move(ui.At(ui.Pinned("List 1")));
        Assert.Equal("You can change playlists when you’re back online.", ui.Shell.Toast?.Detail);
        Assert.False(ui.Playlist("List 1").IsDropTarget);
        Assert.Equal(.4, ui.Pinned("List 1").Opacity);
        await ui.LetGo();
        Assert.Empty(_adds);
        ui.NothingInTheHand();
    }

    [AvaloniaFact]
    public async Task APlaylistInTheRailShowsItsNameAndTakesTheTrack()
    {
        using var ui = await Open(1000);
        ui.Press(ui.Row("Track 4"), 200);
        var tile = ui.Pinned("List 1");
        await ui.Move(ui.At(tile));
        Assert.True(ui.Playlist("List 1").IsDropTarget);
        Assert.True(ToolTip.GetIsOpen(tile));
        await ui.LetGo();
        Assert.False(ToolTip.GetIsOpen(tile));
        Assert.Equal(["List 1: Track 4"], _adds);
        ui.NothingInTheHand();
    }

    [AvaloniaFact]
    public async Task ALongListScrollsWhileThePointerStaysNearItsEdge()
    {
        using var ui = await Open();
        await ScrollsToItsEnd(ui, ui.Pinned("Favourites").FindAncestorOfType<ScrollViewer>()!);
    }

    [AvaloniaFact]
    public async Task InTheLowestWindowTheWholeRailScrolls()
    {
        using var ui = await Open(950, 640);
        ((TrackRowViewModel)ui.Row("Track 1").DataContext!).PlayCommand.Execute(null); // the player bar takes its 88
        await Pump(() => ui.Window.FindControl<Border>("Rail")!.Classes.Contains("lowest"));
        await ScrollsToItsEnd(ui, ui.Find(b => b.Name == "RailSearch").FindAncestorOfType<ScrollViewer>()!);
    }

    private async Task ScrollsToItsEnd(Ui ui, ScrollViewer list)
    {
        ui.Row("Track 4").BringIntoView();
        await Pump(() => false, 100);
        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height - 12), ui.Window)!.Value);
        // To its end: while it scrolls, the next playlist can come under the pointer before the drop
        await Pump(() => list.Offset.Y >= list.Extent.Height - list.Viewport.Height, 20000);
        Assert.True(ui.Playlist("List 29").IsDropTarget);
        await ui.LetGo();
        Assert.Equal(["List 29: Track 4"], _adds);
    }

    [AvaloniaFact]
    public async Task OutOfTheWindowNoPlaylistIsLitAndTheListStandsStill()
    {
        using var ui = await Open();
        var list = ui.Pinned("Favourites").FindAncestorOfType<ScrollViewer>()!;
        var nearEdge = list.TranslatePoint(new Point(60, list.Bounds.Height - 12), ui.Window)!.Value;
        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(nearEdge);
        await Pump(() => list.Offset.Y > 0);
        await ui.Jump(nearEdge.WithX(-40));
        Assert.DoesNotContain(ui.Shell.Playlists, p => p.IsDropTarget);
        var offset = list.Offset.Y;
        await Pump(() => false, 150);
        Assert.Equal(offset, list.Offset.Y);

        // Back in, a playlist lights again
        await ui.Move(list.TranslatePoint(new Point(60, list.Bounds.Height / 2), ui.Window)!.Value);
        Assert.Single(ui.Shell.Playlists, p => p.IsDropTarget);
        await ui.Jump(nearEdge.WithX(-40));
        await ui.LetGo();
        Assert.Empty(_adds);
        ui.NothingInTheHand();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheChipHidesOutOfTheWindowAndShowsAgain(bool escape)
    {
        using var ui = await Open();
        var chip = ui.Window.FindControl<Border>("DragChip")!;
        var inside = ui.At(ui.Pinned("List 1"));
        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(new Point(700, 300));
        var changes = 0;
        chip.PropertyChanged += (_, e) => changes += e.Property == Visual.OpacityProperty ? 1 : 0;
        await ui.Move(inside);
        Assert.Equal(0, changes); // no flicker from one control to the next
        Assert.True(Shows());

        await ui.Jump(inside.WithX(-40));
        Assert.False(Shows());
        await ui.Jump(inside);
        Assert.True(Shows());
        Assert.Equal(inside.X + 12, chip.TranslatePoint(default, ui.Window)!.Value.X, 1);

        await ui.Jump(inside.WithX(-40));
        if (escape) ui.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.LeftMouseButton);
        await ui.LetGo();
        ui.NothingInTheHand();
        ui.Press(ui.Row("Track 4"), 200);
        await ui.Move(inside);
        Assert.True(Shows());
        await ui.LetGo();

        bool Shows() => chip is { IsEffectivelyVisible: true, Opacity: 1 };
    }

    [AvaloniaFact]
    public async Task OfflineTheToastComesOnceForARow()
    {
        using var ui = await Open();
        ui.Shell.Offline = true;
        await Pump(() => false, 50);
        var row = ui.Pinned("List 1");
        ui.Press(ui.Row("Track 1"), 200);
        await ui.Move(ui.At(row, 26)); // its cover
        var toast = ui.Shell.Toast;
        Assert.NotNull(toast);
        await ui.Move(ui.At(row, 80)); // its name
        Assert.Same(toast, ui.Shell.Toast);
        await ui.LetGo();
    }

    [AvaloniaFact]
    public async Task OnlyTheKnownTunesOfAMixGo()
    {
        var mix = new MixDto { Track = Full(Make.Track("Mix")), State = MixState.Ready, Revision = 1, Edited = false, Tunes = [Tune(0, _tracks[2]), Tune(60, null)] };
        _api.Mix(mix.Track.Id, Arg.Any<CancellationToken>()).Returns(mix);
        using var ui = await Open();
        ui.Shell.OpenMix(mix.Track.Id);
        List<Button> rows = [];
        await Pump(() => (rows = ui.Window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("tr") && b.DataContext is TuneRowViewModel).ToList()).Count == 2);
        await ui.Drag(rows[0], ui.Pinned("List 1"));
        await ui.Drag(rows[1], ui.Pinned("List 1"));
        Assert.Equal(["List 1: Track 3"], _adds);
    }

    private static MixTuneDto Tune(int start, SimpleTrackDto? track) => new()
    {
        Id = Guid.NewGuid(), Start = start, End = start + 60, Track = track is null ? null : Full(track), Title = track?.Title, Maybe = false, Over = false, ByUser = false, Matches = [],
    };

    private static TrackDto Full(SimpleTrackDto t) => new()
    {
        Id = t.Id, Title = t.Title, DurationInSeconds = 3600, TrackNumber = 1, DiscNumber = 1, SortIndex = 0, Artists = t.Artists, Genres = [], Favorited = false, Format = t.Format,
        Album = new SimpleAlbumDto { Id = t.Album.Id, Name = "EP", Artists = [], Type = AlbumType.Album, ReleaseYear = 2025, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false },
    };
}
