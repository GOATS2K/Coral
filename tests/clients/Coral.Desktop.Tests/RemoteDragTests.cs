using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Dragging tracks of a server on another computer into other apps, with the mouse on the real window. The files go to a list in place of the system's drag.</summary>
[Collection(nameof(Snapshots))]
public sealed class RemoteDragTests : IDisposable
{
    private static readonly Point Outside = new(-60, 300);
    private readonly ICoralApi _api = Make.Api();
    private readonly RemoteFiles _server;
    private readonly DownloadStore _store;
    private readonly FullDisk _disk;
    private readonly string _root = TestTemp.Dir("remote-drag").FullName;
    private readonly List<SimpleTrackDto> _tracks = Enumerable.Range(1, 4).Select(i => Make.Track($"Track {i}")).ToList();
    private readonly PlaylistDto _playlist;
    private readonly List<string[]> _dragged = [];
    private readonly List<string> _adds = [];
    private readonly List<int?> _places = [];
    private readonly bool _fetches = FileDrag.Fetches;
    private ShellViewModel _shell = null!;
    private MainWindow _window = null!;
    private Point _at;

    public RemoteDragTests()
    {
        FileDrag.Fetches = true;
        FileDrag.Override = files => _dragged.Add(files.Select(f => $"{Path.GetFileName(f)}: {File.ReadAllText(f)}").ToArray());
        _server = new RemoteFiles(_api);
        _disk = new FullDisk(Path.Combine(_root, "index"));
        _store = new DownloadStore(() => _api, Path.Combine(_root, "music"), _disk, _server, TimeProvider.System);
        foreach (var t in _tracks) _server.Put(t, $"{t.Title}.flac", $"bytes of {t.Title}");
        _playlist = new PlaylistDto
        {
            Id = Guid.NewGuid(), Name = "Set", Description = "", TrackCount = 2, DurationInSeconds = 1, Artworks = [],
            CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = _tracks.Take(2).Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
        };
        _api.Playlists(Arg.Any<CancellationToken>()).Returns([new PlaylistSummaryDto
        {
            Id = _playlist.Id, Name = "Set", Description = "", TrackCount = 2, DurationInSeconds = 1, Artworks = [], CreatedAt = _playlist.CreatedAt, UpdatedAt = _playlist.UpdatedAt,
        }]);
        _api.Playlist(_playlist.Id, Arg.Any<CancellationToken>()).Returns(_playlist);
        _api.AddToPlaylist(_playlist.Id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>(), Arg.Any<int?>()).Returns(call =>
        {
            _places.Add(call.Arg<int?>());
            _adds.AddRange(call.Arg<IReadOnlyList<Guid>>().Select(id => _tracks.First(t => t.Id == id).Title));
            return _playlist;
        });
        _api.RecommendationsForPlaylist(_playlist.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(_tracks.Skip(2).ToList()));
    }

    public void Dispose()
    {
        FileDrag.Override = null;
        FileDrag.Fetches = _fetches;
        _server.Hold.TrySetResult();
        _window?.Close();
        _store.Close();
    }

    private async Task Open()
    {
        var ui = await ViewShell.Create(_api, name: "remote-drag", downloads: _store);
        _shell = ui.Shell;
        _window = ui.Window(1280, 1000);
        _shell.OpenPlaylist(_playlist.Id, "Set");
        await Pump(() => _window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tr")) >= 4);
        Assert.False(_shell.CanShowFiles);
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

    private static Task Idle(int ms = 80) => Pump(() => false, ms);
    private Button Row(string title) => _window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tr") && b.DataContext is TrackRowViewModel r && r.Title == title);
    private Button Pinned(string name) => _window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Classes.Contains("pl") && Avalonia.Automation.AutomationProperties.GetName(b) == name);
    private Point At(Control c, double x = 60) => c.TranslatePoint(new Point(x, c.Bounds.Height / 2), _window)!.Value;
    private void Press(string title) => _window.MouseDown(_at = At(Row(title), 200), MouseButton.Left);
    private async Task Move(Point to) { _window.MouseMove(_at = to, RawInputModifiers.LeftMouseButton); await Idle(20); }
    private async Task LetGo() { _window.MouseUp(_at, MouseButton.Left); await Idle(); }
    private DragFetchWindow? Chip => _window.OwnedWindows.OfType<DragFetchWindow>().SingleOrDefault(w => w.IsVisible);
    private string[] HalfFiles => Directory.GetFiles(_root, "*.part", SearchOption.AllDirectories);

    /// <summary>Holds the track outside the window until its file is there, and moves once more.</summary>
    private async Task DragOut(string title)
    {
        Press(title);
        await Move(Outside);
        await Pump(() => { _window.MouseMove(_at = _at.WithX(_at.X - 1), RawInputModifiers.LeftMouseButton); return _dragged.Count > 0; });
    }

    [AvaloniaTheory]
    [InlineData("Track 3")] // More like this
    [InlineData("Track 1")] // a row that changes places
    public async Task ATrackIsFetchedOutsideTheWindowAndGivenWhole(string title)
    {
        await Open();
        await DragOut(title);
        await LetGo();
        Assert.Equal([$"{title}.flac: bytes of {title}"], Assert.Single(_dragged));
        Assert.Null(_shell.Dragged);
        Assert.Null(_shell.Toast);
        Assert.Null(_shell.Player.Current);
        Assert.Null(Chip);

        // The second time it is there
        _dragged.Clear();
        await DragOut(title);
        await LetGo();
        Assert.Single(_dragged);
        Assert.Single(_server.Fetched);
    }

    [AvaloniaFact]
    public async Task NothingIsFetchedBeforeTheTracksLeaveTheWindow()
    {
        await Open();
        // Passing over, a click, a change of places, a small way out with no button
        _window.MouseMove(At(Row("Track 3"), 200));
        _window.MouseMove(Outside);
        Press("Track 3");
        await LetGo();
        Assert.Equal("Track 3", _shell.Player.Current?.Track.Title);
        Press("Track 1");
        await Move(At(Row("Track 2"), 200) + new Point(0, 15));
        await LetGo();
        await _api.Received(1).MovePlaylistTrack(_playlist.Id, _playlist.Tracks[0].Id, 1, Arg.Any<CancellationToken>());

        // To a playlist: at once, with nothing fetched
        Press("Track 3");
        await Move(At(Row("Track 3"), 260));
        await Move(At(Pinned("Set")));
        Assert.True(_shell.Playlists[0].IsDropTarget);
        await LetGo();
        Assert.Equal(["Track 3"], _adds);
        Press("Track 4");
        await Move(At(Pinned("Favourites")));
        await LetGo();
        Assert.Equal("Tracks can only go to playlists.", _shell.Toast?.Text);

        await _api.DidNotReceiveWithAnyArgs().TrackFileNow(default);
        Assert.Empty(_server.Fetched);
        Assert.Empty(_dragged);
    }

    [AvaloniaFact]
    public async Task PickedTracksComeTogetherInListOrderAndTheChipFollows()
    {
        await Open();
        foreach (var t in new[] { "Track 2", "Track 1" })
        {
            var at = At(Row(t), 200);
            _window.MouseDown(at, MouseButton.Left, RawInputModifiers.Control);
            _window.MouseUp(at, MouseButton.Left, RawInputModifiers.Control);
            await Idle(50);
        }
        _server.Hold = new();
        Press("Track 2");
        await Move(Outside);
        await Pump(() => Chip is not null);
        var fetch = Assert.IsType<DragFetch>(Chip!.DataContext);
        Assert.Equal(("2 tracks", "Getting 2 files"), (fetch.Text, fetch.Status));
        await Pump(() => fetch.Fraction > 0);
        Assert.InRange(fetch.Fraction, .1, .5);
        var before = Chip!.Position;
        await Move(Outside + new Point(-30, 20));
        Assert.Equal(before + new PixelPoint(-30, 20), Chip!.Position);
        Assert.Empty(_dragged);

        // Back in the window it is the window's own chip, and out again
        await Move(new Point(700, 500));
        Assert.Null(Chip);
        await Move(Outside);
        Assert.NotNull(Chip);

        _server.Hold.SetResult();
        await Idle(300);
        Assert.Empty(_dragged); // the system's drag needs a move
        await Move(Outside + new Point(-3, 0));
        await LetGo();
        Assert.Equal(["Track 1.flac: bytes of Track 1", "Track 2.flac: bytes of Track 2"], Assert.Single(_dragged));
        Assert.Null(Chip);
    }

    [AvaloniaFact]
    public async Task LetGoTooEarlyTheFetchGoesOnAndTheNextDragHasTheFile()
    {
        await Open();
        _server.Hold = new();
        Press("Track 3");
        await Move(Outside);
        await Pump(() => HalfFiles.Length == 1);
        await LetGo();
        Assert.Null(_shell.Dragged);
        Assert.Null(Chip);
        Assert.Equal(("Track 3", "Getting file", true), (_shell.Toast?.Text, _shell.Toast?.Detail, _shell.Toast?.Sticky));
        Assert.True(_shell.Toast?.HasProgress);
        _server.Hold.SetResult();
        await Pump(() => _shell.Toast?.Detail == "Ready. Drag it again.");
        Assert.Equal(("Track 3", "Ready. Drag it again.", false), (_shell.Toast?.Text, _shell.Toast?.Detail, _shell.Toast?.Sticky));
        Assert.Empty(_dragged);

        await DragOut("Track 3");
        await LetGo();
        Assert.Single(_dragged);
        Assert.Single(_server.Fetched);
    }

    [AvaloniaFact]
    public async Task ASecondDragDuringTheFetchTakesItsFileAndNoToastSaysReady()
    {
        await Open();
        _server.Hold = new();
        Press("Track 3");
        await Move(Outside);
        await Pump(() => HalfFiles.Length == 1);
        await LetGo();
        Press("Track 3");
        await Move(Outside);
        _server.Hold.SetResult();
        await Pump(() => _shell.Toast is null);
        Assert.Null(_shell.Toast);
        await Pump(() => { _window.MouseMove(_at = _at.WithX(_at.X - 1), RawInputModifiers.LeftMouseButton); return _dragged.Count > 0; });
        await LetGo();
        Assert.Single(_dragged);
        Assert.Single(_server.Fetched);
        Assert.Null(_shell.Toast);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadyIsSaidWithOtherTracksInTheHand(bool outside)
    {
        await Open();
        _server.Hold = new();
        Press("Track 3");
        await Move(Outside);
        await Pump(() => HalfFiles.Length == 1);
        await LetGo();
        Press("Track 4");
        await Move(outside ? Outside : At(Row("Track 4"), 260));
        Assert.Equal("Track 4", _shell.Dragged?.Text);
        _server.Hold.SetResult();
        await Pump(() => _shell.Toast?.Detail == "Ready. Drag it again.");
        Assert.Equal(("Track 3", "Ready. Drag it again."), (_shell.Toast?.Text, _shell.Toast?.Detail));
        Assert.Equal("Track 4", _shell.Dragged?.Text);
        await LetGo();
    }

    [AvaloniaTheory]
    [InlineData("escape")]
    [InlineData("window")]
    [InlineData("playlist")]
    [InlineData("page")] // the open playlist's, which takes them between its rows
    public async Task GivenUpTheHalfFileGoes(string how)
    {
        await Open();
        _server.Hold = new();
        Press("Track 3");
        await Move(Outside);
        await Pump(() => HalfFiles.Length == 1);
        if (how == "escape") _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        if (how == "window") await Move(new Point(700, 60));
        if (how == "playlist") await Move(At(Pinned("Set")));
        if (how == "page") await Move(At(Row("Track 2"), 200) - new Point(0, 15));
        await LetGo();
        await Pump(() => HalfFiles.Length == 0);
        Assert.Empty(HalfFiles);
        Assert.Null(_shell.Dragged);
        var added = how is "playlist" or "page";
        Assert.Equal(added ? ["Track 3"] : [], _adds);
        Assert.Equal(how switch { "playlist" => [null], "page" => [1], _ => new List<int?>() }, _places);
        Assert.Equal(added ? "Added to Set" : null, _shell.Toast?.Text);
        Assert.Empty(_dragged);
    }

    [AvaloniaTheory]
    [InlineData("away", "Couldn’t reach the server.")]
    [InlineData("full", "This computer is out of space.")]
    [InlineData("cut", "The download stopped. Try again.")]
    [InlineData("error", "The download stopped. Try again.")]
    [InlineData("gone", "Can’t find this file.")]
    public async Task AFailureIsSaidOnceAndAPlaylistStillTakesTheTrack(string how, string text)
    {
        await Open();
        _server.Away = how == "away";
        _disk.Full = how == "full";
        _server.Cut = how == "cut";
        if (how is "error" or "gone") _api.TrackFileNow(_tracks[2].Id, Arg.Any<CancellationToken>()).Returns<TrackFileInfoDto>(_ => throw new CoralApiException(
            new ApiError { Error = "x" }, how == "gone" ? System.Net.HttpStatusCode.NotFound : System.Net.HttpStatusCode.InternalServerError));
        Press("Track 3");
        await Move(Outside);
        await Pump(() => _shell.Toast is not null);
        Assert.Equal(text, _shell.Toast?.Text);
        Assert.Equal(how == "away", _shell.Offline);
        await Idle(250);
        Assert.Null(Chip);
        Assert.NotNull(_shell.Dragged);
        var asked = _api.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ICoralApi.TrackFileNow));
        await Move(Outside + new Point(-9, 0));
        Assert.Equal(asked, _api.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(ICoralApi.TrackFileNow)));
        if (how == "away") { await LetGo(); return; }
        await Move(At(Pinned("Set")));
        await LetGo();
        Assert.Equal(["Track 3"], _adds);
        Assert.Empty(_dragged);
    }

    [AvaloniaFact]
    public async Task SignOutStopsTheFetchAndItsToast()
    {
        await Open();
        _server.Hold = new();
        Press("Track 3");
        await Move(Outside);
        await Pump(() => HalfFiles.Length == 1);
        await LetGo();
        _shell.SignOut();
        await Pump(() => HalfFiles.Length == 0);
        Assert.Empty(HalfFiles);
        Assert.Null(_shell.Toast);
    }

    [AvaloniaFact]
    public async Task OnLinuxNothingIsFetchedAndPlaylistsStillTakeTracks()
    {
        FileDrag.Fetches = false;
        await Open();
        Press("Track 3");
        await Move(Outside);
        await Move(At(Pinned("Set")));
        await LetGo();
        Assert.Equal(["Track 3"], _adds);
        await _api.DidNotReceiveWithAnyArgs().TrackFileNow(default);
    }
}
