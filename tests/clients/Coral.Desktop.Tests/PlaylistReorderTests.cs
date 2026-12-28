using System.Net;
using Avalonia;
using Avalonia.Automation;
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
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// Reordering a playlist (#408): the page moves the entry at once and sends PUT .../position with the entry's id; a
/// failed save puts the server's order back with a toast; offline nothing moves. A queue started from it follows (#560). Then the real view: a mouse drag, a
/// click, a More like this row, and Alt+↑ / Alt+↓.
/// </summary>
[Collection(nameof(Snapshots))]
public class PlaylistReorderTests
{
    /// <summary>A fake server playlist: a move does what the server does (remove, insert at the 0-based position).</summary>
    private sealed class Server
    {
        public readonly Guid Id = Guid.NewGuid();
        public List<PlaylistTrackDto> Entries;
        public readonly List<MoveCall> Moves = [];
        public bool Fail;

        public Server(IReadOnlyList<SimpleTrackDto> tracks) =>
            Entries = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList();

        public PlaylistDto Dto() => new()
        {
            Id = Id, Name = "Late night rollers", Description = "", TrackCount = Entries.Count, DurationInSeconds = Entries.Sum(e => e.Track.DurationInSeconds),
            Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = Entries.Select((e, i) => e with { Position = i }).ToList(),
        };

        public PlaylistDto Move(Guid entry, int position)
        {
            Moves.Add(new MoveCall(entry, position));
            if (Fail) throw new CoralApiException(new ApiError { Error = "Something went wrong." }, HttpStatusCode.InternalServerError);
            var e = Entries.Single(x => x.Id == entry);
            Entries.Remove(e);
            Entries.Insert(position, e);
            return Dto();
        }
    }

    /// <summary>One PUT .../position the fake server got: the entry and its new 0-based place.</summary>
    private sealed record MoveCall(Guid Entry, int Position);

    /// <summary>A page's API with its fake server behind it.</summary>
    private sealed record Setup(ICoralApi Api, Server Server);

    private static Setup Make(int count = 5, bool twice = false)
    {
        var tracks = Enumerable.Range(1, count).Select(i => Coral.Desktop.Tests.Make.Track($"Track {i}")).ToList();
        if (twice) tracks.Add(tracks[1]);
        var server = new Server(tracks);
        var api = Coral.Desktop.Tests.Make.Api();
        api.Playlist(server.Id, Arg.Any<CancellationToken>()).Returns(_ => server.Dto());
        api.RecommendationsForPlaylist(server.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([Coral.Desktop.Tests.Make.Track("Like 1"), Coral.Desktop.Tests.Make.Track("Like 2")]));
        api.MovePlaylistTrack(server.Id, Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async c =>
            {
                await Task.Yield(); // the answer comes later, as from a real server
                return server.Move(c.ArgAt<Guid>(1), c.ArgAt<int>(2));
            });
        return new Setup(api, server);
    }

    private static async Task<PlaylistPageViewModel> Open(ViewShell ui, Server server)
    {
        ui.Shell.OpenPlaylist(server.Id, "Late night rollers");
        await Pump(() => ui.Shell.CurrentPage is PlaylistPageViewModel { IsLoading: false, RecommendationsLoaded: true });
        return Assert.IsType<PlaylistPageViewModel>(ui.Shell.CurrentPage);
    }

    private static List<string> Titles(PlaylistPageViewModel page) => page.Tracks.Select(t => t.Title).ToList();
    private static List<Guid> Entries(PlaylistPageViewModel page) => page.Tracks.Select(t => t.PlaylistTrackId!.Value).ToList();

    [AvaloniaTheory]
    [InlineData(3, 1, new[] { 1, 4, 2, 3, 5 })] // up
    [InlineData(1, 3, new[] { 1, 3, 4, 2, 5 })] // down
    [InlineData(4, 0, new[] { 5, 1, 2, 3, 4 })] // to the first place
    [InlineData(0, 4, new[] { 2, 3, 4, 5, 1 })] // to the last place
    public async Task AMoveShowsAtOnceAndSavesTheEntry(int from, int to, int[] order)
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder");
        var page = await Open(ui, server);
        var entry = page.Tracks[from].PlaylistTrackId!.Value;

        page.Move(from, to);
        Assert.Equal(order.Select(i => $"Track {i}"), Titles(page));
        await page.Saved;
        Assert.Equal([new MoveCall(entry, to)], server.Moves);
        Assert.Equal(server.Entries.Select(e => e.Id), Entries(page));
        // A row plays from its new place.
        page.Tracks[to].PlayCommand.Execute(null);
        Assert.Equal(to, ui.Player.Index);
        Assert.Equal(page.Tracks.Select(t => t.Track.Id), ui.Player.Queue.Select(q => q.Track.Id));
    }

    [AvaloniaFact]
    public async Task TheSameTrackTwiceMovesTheRightCopy()
    {
        var (api, server) = Make(count: 3, twice: true); // Track 1, Track 2, Track 3, Track 2
        var ui = await ViewShell.Create(api, name: "reorder-twice");
        var page = await Open(ui, server);
        var second = page.Tracks[3].PlaylistTrackId!.Value;
        Assert.NotEqual(page.Tracks[1].PlaylistTrackId, second);

        page.Move(3, 0);
        await page.Saved;
        Assert.Equal([new MoveCall(second, 0)], server.Moves);
        Assert.Equal(["Track 2", "Track 1", "Track 2", "Track 3"], Titles(page));
        Assert.Equal(second, page.Tracks[0].PlaylistTrackId);
    }

    [AvaloniaFact]
    public async Task MovesAreSentInOrder()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-order");
        var page = await Open(ui, server);
        page.Move(0, 1);
        page.Move(1, 2);
        page.Move(4, 0);
        await page.Saved;
        Assert.Equal(3, server.Moves.Count);
        Assert.Equal(["Track 5", "Track 2", "Track 3", "Track 1", "Track 4"], Titles(page));
        Assert.Equal(server.Entries.Select(e => e.Id), Entries(page));
    }

    [AvaloniaFact]
    public async Task AFailedSavePutsTheOldOrderBack()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-fail");
        var page = await Open(ui, server);
        var before = Titles(page);
        server.Fail = true;

        page.Move(0, 3);
        Assert.Equal("Track 1", page.Tracks[3].Title);
        await page.Saved;
        Assert.Equal(before, Titles(page));
        Assert.Equal("Couldn’t move Track 1", ui.Shell.Toast?.Line);
        Assert.False(ui.Shell.Offline);
    }

    [AvaloniaFact]
    public async Task OfflineNothingMoves()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-offline");
        var page = await Open(ui, server);
        ui.Shell.Offline = true;

        page.Move(0, 2);
        await page.Saved;
        Assert.Equal(["Track 1", "Track 2", "Track 3", "Track 4", "Track 5"], Titles(page));
        Assert.Empty(server.Moves);
        await api.DidNotReceive().MovePlaylistTrack(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.Equal("You’re offline", ui.Shell.Toast?.Line);
        Assert.Equal("You can change playlists when you’re back online.", ui.Shell.Toast?.Detail);
    }

    // MARK: The queue (#560)

    private static List<string> Queue(ViewShell ui) => ui.Player.Queue.Select(q => q.Track.Title).ToList();
    private static List<string> Numbered(params int[] order) => order.Select(i => $"Track {i}").ToList();
    private static QueueItem Extra(string title) => new(Coral.Desktop.Tests.Make.Track(title), null);

    [AvaloniaFact]
    public async Task ThePlayingQueueFollows()
    {
        var (api, server) = Make();
        var engine = new FakeEngine();
        var ui = await ViewShell.Create(api, engine, name: "reorder-queue");
        var page = await Open(ui, server);
        page.PlayOrPauseCommand.Execute(null);
        ui.Player.Position = 42;
        engine.Calls.Clear();

        page.Move(4, 1);
        Assert.Equal(Numbered(1, 5, 2, 3, 4), Queue(ui)); // before the save
        Assert.EndsWith(ui.Player.Queue[1].Track.Id.ToString(), engine.Playlist[1].AbsolutePath);
        page.Move(0, 2); // the playing row itself
        await page.Saved;
        Assert.Equal(Numbered(5, 2, 1, 3, 4), Queue(ui));
        Assert.Equal("Track 1", ui.Player.Current?.Track.Title);
        Assert.Equal(42, ui.Player.Position);
        Assert.True(page.Tracks[2].IsPlaying);
        Assert.All(engine.Calls, c => Assert.True(c == "clear-upcoming" || c.StartsWith("append"), c));
        ui.Player.Next();
        Assert.Equal("Track 3", ui.Player.Current?.Track.Title);
    }

    [AvaloniaFact]
    public async Task ShuffleKeepsItsOrderAndShuffleOffGivesTheNewOne()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-shuffle");
        var page = await Open(ui, server);
        page.ShufflePlayCommand.Execute(null);
        var shuffled = Queue(ui);
        var playing = ui.Player.Current;

        page.Move(4, 0);
        page.Move(1, 3);
        await page.Saved;
        Assert.Equal(shuffled, Queue(ui));
        ui.Player.Shuffle = false;
        Assert.Equal(Numbered(5, 2, 3, 1, 4), Queue(ui));
        Assert.Equal(playing?.Id, ui.Player.Current?.Id);
    }

    [AvaloniaFact]
    public async Task AFailedSaveWithShuffleOnPutsTheOrderForShuffleOffBack()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-shuffle-fail");
        var page = await Open(ui, server);
        page.ShufflePlayCommand.Execute(null);
        server.Fail = true;
        page.Move(4, 0);
        await page.Saved;
        ui.Player.Shuffle = false;
        Assert.Equal(Numbered(1, 2, 3, 4, 5), Queue(ui));
    }

    [AvaloniaFact]
    public async Task AFailedSavePutsTheQueueBackExactly()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-queue-fail");
        var page = await Open(ui, server);
        page.PlayOrPauseCommand.Execute(null);
        ui.Player.Enqueue([Extra("Added")]);
        ui.Player.Move(4, 1); // Up next in the user's own order
        var before = Queue(ui);
        server.Fail = true;

        page.Move(0, 4); // three moves on their way
        page.Move(2, 0);
        page.Move(1, 3);
        Assert.NotEqual(before, Queue(ui));
        await page.Saved;
        Assert.Equal(before, Queue(ui));
        Assert.Equal(Numbered(1, 2, 3, 4, 5), Titles(page));
        Assert.Equal("Track 1", ui.Player.Current?.Track.Title);
    }

    [AvaloniaFact]
    public async Task ASecondMoveThatFailsKeepsTheFirst()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-second-fail");
        var page = await Open(ui, server);
        page.PlayOrPauseCommand.Execute(null);
        page.Move(4, 1);
        await page.Saved;
        server.Fail = true;
        page.Move(2, 4);
        await page.Saved;
        Assert.Equal(Numbered(1, 5, 2, 3, 4), Titles(page));
        Assert.Equal(Numbered(1, 5, 2, 3, 4), Queue(ui));
    }

    [AvaloniaFact]
    public async Task AFailedSaveKeepsWhatHappenedMeanwhile()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-meanwhile");
        var page = await Open(ui, server);
        page.PlayOrPauseCommand.Execute(null);
        server.Fail = true;

        page.Move(4, 1);
        ui.Player.Next();
        await page.Saved;
        Assert.Equal(Numbered(1, 2, 3, 4, 5), Queue(ui));
        Assert.Equal("Track 5", ui.Player.Current?.Track.Title);

        ui.Player.Jump(0);
        page.Move(4, 1);
        ui.Player.PlayNext([Extra("Next up")]);
        await page.Saved;
        Assert.Equal(["Track 1", "Next up", "Track 2", "Track 3", "Track 4", "Track 5"], Queue(ui));
    }

    [AvaloniaFact]
    public async Task TheServersOwnOrderReachesTheQueue()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-other-order");
        var page = await Open(ui, server);
        page.PlayOrPauseCommand.Execute(null);
        (server.Entries[2], server.Entries[3]) = (server.Entries[3], server.Entries[2]); // moved from another app
        page.Move(4, 1);
        await page.Saved;
        Assert.Equal(Numbered(1, 5, 2, 4, 3), Titles(page));
        Assert.Equal(Titles(page), Queue(ui));
    }

    [AvaloniaFact]
    public async Task ThePlayingCopyStaysTheRightOne()
    {
        var (api, server) = Make(count: 3, twice: true); // Track 1, Track 2, Track 3, Track 2
        var ui = await ViewShell.Create(api, name: "reorder-queue-twice");
        var page = await Open(ui, server);
        page.Tracks[3].PlayCommand.Execute(null);
        var playing = ui.Player.Current!.Id;
        ui.Player.Remove(ui.Player.Queue[1].Id); // the first copy leaves the queue
        page.Move(3, 0);
        await page.Saved;
        Assert.Equal(["Track 2", "Track 1", "Track 3"], Queue(ui));
        Assert.Equal(playing, ui.Player.Current?.Id);
        Assert.Equal(0, ui.Player.Index);
    }

    [AvaloniaFact]
    public async Task AnotherPlaylistOrAlbumInTheQueueStays()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-other");
        var page = await Open(ui, server);
        var tracks = server.Entries.Select(e => e.Track).ToList();
        // The same tracks, from an album and from another playlist
        ui.Shell.Play(tracks, 0, new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        page.Move(4, 1);
        await page.Saved;
        Assert.Equal(Numbered(1, 2, 3, 4, 5), Queue(ui));
        var other = Guid.NewGuid();
        ui.Player.Play(server.Entries.Select(e => QueueItem.Of(e, other)).ToList(), 0, new PlaybackContext(PlaybackContextKind.Playlist, other));
        var before = Queue(ui);
        page.Move(4, 1);
        await page.Saved;
        Assert.Equal(before, Queue(ui));
    }

    [AvaloniaFact]
    public async Task OfflineTheQueueStays()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-queue-offline");
        var page = await Open(ui, server);
        page.PlayOrPauseCommand.Execute(null);
        ui.Shell.Offline = true;
        page.Move(4, 1);
        await page.Saved;
        Assert.Equal(Numbered(1, 2, 3, 4, 5), Queue(ui));
    }

    [AvaloniaFact]
    public async Task PlayedFromItsCardItFollowsToo()
    {
        var (api, server) = Make(count: 3, twice: true);
        var ui = await ViewShell.Create(api, name: "reorder-card");
        var page = await Open(ui, server);
        await ui.Shell.PlayFromStart(new PlaylistTarget(server.Id, "Late night rollers"));
        Assert.Equal(Entries(page), ui.Player.Queue.Select(q => q.PlaylistEntry!.Value));
        page.Move(3, 1);
        await page.Saved;
        Assert.Equal(Entries(page), ui.Player.Queue.Select(q => q.PlaylistEntry!.Value));
    }

    // MARK: The view

    [AvaloniaFact]
    public async Task DraggingARowMovesItAndAClickStillPlays()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-drag");
        var window = ui.Window();
        try
        {
            var page = await Open(ui, server);
            var view = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            await Pump(() => Rows(view).Count == 5);
            var rows = Rows(view);
            var line = view.FindControl<Border>("DropLine")!;

            // Drag Track 1 to the gap above Track 4: it lands third.
            var from = Centre(rows[0], window);
            var over = rows[3].TranslatePoint(new Point(200, 10), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Point(0, 10), RawInputModifiers.LeftMouseButton);
            window.MouseMove(over, RawInputModifiers.LeftMouseButton);
            await Pump(() => line.IsVisible);
            Assert.Contains("dragging", rows[0].Classes);
            window.MouseUp(over, MouseButton.Left);
            await page.Saved;
            Assert.False(line.IsVisible);
            Assert.Equal(["Track 2", "Track 3", "Track 1", "Track 4", "Track 5"], Titles(page));
            Assert.Null(ui.Player.Current); // letting go after a drag never plays

            // A click plays.
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            var row = Rows(view)[1];
            window.MouseDown(Centre(row, window), MouseButton.Left);
            window.MouseUp(Centre(row, window), MouseButton.Left);
            await Pump(() => ui.Player.Current is not null);
            Assert.Equal("Track 3", ui.Player.Current?.Track.Title);

            // A drag while it plays: the queue follows.
            window.MouseDown(Centre(Rows(view)[4], window), MouseButton.Left);
            window.MouseMove(Centre(Rows(view)[4], window) - new Point(0, 10), RawInputModifiers.LeftMouseButton);
            over = Rows(view)[2].TranslatePoint(new Point(200, 10), window)!.Value;
            window.MouseMove(over, RawInputModifiers.LeftMouseButton);
            await Pump(() => line.IsVisible);
            window.MouseUp(over, MouseButton.Left);
            await page.Saved;
            Assert.Equal(["Track 2", "Track 3", "Track 5", "Track 1", "Track 4"], Titles(page));
            Assert.Equal(Titles(page), Queue(ui));
            Assert.Equal("Track 3", ui.Player.Current?.Track.Title);

            // A More like this row moves no row: the line shows where it would be added (TrackDragTests), and in the sidebar nothing takes it.
            var rec = view.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tr") && !Rows(view).Contains(b));
            var at = Centre(rec, window);
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(Centre(Rows(view)[0], window), RawInputModifiers.LeftMouseButton);
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            Assert.True(line.IsVisible);
            window.MouseMove(new Point(100, 60), RawInputModifiers.LeftMouseButton);
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            Assert.False(line.IsVisible);
            window.MouseUp(new Point(100, 60), MouseButton.Left);
            await page.Saved;
            Assert.Equal(["Track 2", "Track 3", "Track 5", "Track 1", "Track 4"], Titles(page));
            Assert.Equal(2, server.Moves.Count);

            // Titles keep 36 free at their end for the handle; other rows don't.
            Assert.All(Rows(view), r => Assert.Equal(new Thickness(16, 0, 36, 0), Titles(r).Margin));
            Assert.Equal(new Thickness(16, 0, 0, 0), Titles(rec).Margin);

            // A playlist row's description names the move keys.
            Assert.EndsWith("Actions: Shift+F10. Move: Alt+Up or Alt+Down.", AutomationProperties.GetHelpText(Rows(view)[0]));
            Assert.DoesNotContain("Move:", AutomationProperties.GetHelpText(rec) ?? "");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DraggingNearTheBottomEdgeScrollsThePage()
    {
        var (api, server) = Make(count: 40);
        var ui = await ViewShell.Create(api, name: "reorder-edge");
        var window = ui.Window(height: 700);
        try
        {
            var page = await Open(ui, server);
            var view = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            await Pump(() => Rows(view).Count > 0);
            var scroller = view.FindAncestorOfType<ScrollViewer>()!;
            Assert.Equal(0, scroller.Offset.Y);
            var from = Centre(Rows(view)[0], window);
            var edge = scroller.TranslatePoint(new Point(400, scroller.Bounds.Height - 8), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Point(0, 10), RawInputModifiers.LeftMouseButton);
            window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
            await Pump(() => scroller.Offset.Y > 200);
            Assert.True(scroller.Offset.Y > 200, $"scrolled {scroller.Offset.Y}");
            // Only the dragged track is lifted, also once its row has scrolled away and the row containers are reused.
            Assert.Equal(["Track 1"], page.Tracks.Where(t => t.Dragging).Select(t => t.Title));
            Assert.All(Rows(view).Where(b => b.Classes.Contains("dragging")), b => Assert.Equal("Track 1", ((TrackRowViewModel)b.DataContext!).Title));
            window.MouseUp(edge, MouseButton.Left);
            await page.Saved;
            Assert.DoesNotContain(page.Tracks, t => t.Dragging);
            Assert.DoesNotContain(Rows(view), b => b.Classes.Contains("dragging"));
            // It lands where the pointer let go, far below its first place.
            Assert.True(page.Tracks.IndexOf(page.Tracks.Single(t => t.Title == "Track 1")) > 5);
            Assert.Single(server.Moves);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OfflineADragShowsTheToast()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-drag-offline");
        var window = ui.Window();
        try
        {
            var page = await Open(ui, server);
            var view = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            await Pump(() => Rows(view).Count == 5);
            ui.Shell.Offline = true;
            var from = Centre(Rows(view)[0], window);
            var to = Centre(Rows(view)[3], window);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + new Point(0, 10), RawInputModifiers.LeftMouseButton);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            await page.Saved;
            Assert.Equal("You’re offline", ui.Shell.Toast?.Line);
            Assert.Equal("Track 1", page.Tracks[0].Title);
            Assert.Empty(server.Moves);

            // Letting go over the row it started on doesn't play it (or say it isn't downloaded).
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            ui.Shell.Toast = null;
            var row = Rows(view)[1];
            var start = Centre(row, window);
            var end = start + new Point(40, 8);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Point(10, 0), RawInputModifiers.LeftMouseButton);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Null(ui.Player.Current);
            Assert.Equal("You’re offline", ui.Shell.Toast?.Line);
            Assert.Empty(server.Moves);

            // A plain click afterwards still reaches the row (no pointer left captured).
            window.MouseDown(start, MouseButton.Left);
            window.MouseUp(start, MouseButton.Left);
            await Pump(() => ui.Shell.Toast?.Line != "You’re offline");
            Assert.Equal("Track 2 isn’t downloaded", ui.Shell.Toast?.Line);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AltUpAndDownMoveTheFocusedRow()
    {
        var (api, server) = Make();
        var ui = await ViewShell.Create(api, name: "reorder-keys");
        var window = ui.Window();
        try
        {
            var page = await Open(ui, server);
            var view = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            await Pump(() => Rows(view).Count == 5);
            page.PlayOrPauseCommand.Execute(null);
            Rows(view)[1].Focus(NavigationMethod.Tab);

            window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
            await Pump(() => Focused(window)?.DataContext is TrackRowViewModel { Title: "Track 2" } && Rows(view).IndexOf(Focused(window)!) == 2);
            Assert.Equal(["Track 1", "Track 3", "Track 2", "Track 4", "Track 5"], Titles(page));
            Assert.Equal(Titles(page), Queue(ui));
            Assert.Equal(2, Rows(view).IndexOf(Focused(window)!));

            window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            await Pump(() => Titles(page)[0] == "Track 2" && Rows(view).IndexOf(Focused(window)!) == 0);
            Assert.Equal(["Track 2", "Track 1", "Track 3", "Track 4", "Track 5"], Titles(page));
            // The first row can't go higher.
            window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.ArrowUp, null);
            await page.Saved;
            Assert.Equal(3, server.Moves.Count);
            Assert.Equal(server.Entries.Select(e => e.Id), Entries(page));
            Assert.Equal(Titles(page), Queue(ui));
            Assert.Equal("Track 1", ui.Player.Current?.Track.Title);
        }
        finally
        {
            window.Close();
        }
    }

    private static StackPanel Titles(Button row) => row.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("titles"));

    private static Button? Focused(TopLevel window) =>
        (window.FocusManager?.GetFocusedElement() as Visual)?.FindAncestorOfType<Button>(includeSelf: true);

    private static List<Button> Rows(PlaylistView view) =>
        view.FindControl<ItemsControl>("Rows")!.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr"))
            .OrderBy(b => b.TranslatePoint(default, view)?.Y ?? 0).ToList();

    private static Point Centre(Control c, Visual window) => c.TranslatePoint(new Point(200, c.Bounds.Height / 2), window)!.Value;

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
