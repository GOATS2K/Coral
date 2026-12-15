using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>W4 menus and the queue actions behind them.</summary>
public class MenuTests
{
    private readonly FakeEngine _engine = new();
    private readonly Player _player;
    private readonly ShellViewModel _shell;

    public MenuTests()
    {
        _player = new Player(_engine, () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-menu-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = Make.Api(),
        };
    }

    private static IReadOnlyList<string> Labels(IReadOnlyList<MenuEntry> menu) => menu.Select(m => m.IsSeparator ? "—" : m.Label).ToList();

    [Fact]
    public void TrackMenuHasTheRightOrder()
    {
        var menu = _shell.TrackMenu(new TrackTarget(Make.Track("A")));
        Assert.Equal(["Play next", "Add to queue", "Start radio", "Add to playlist", "Download", "Add to favourites", "—", "Go to Album", "Go to Artist", "—", "Don’t recommend this track"], Labels(menu));
        Assert.Equal("New playlist", menu[3].Children![0].Label);
    }

    [Fact]
    public void QueueRowMenuEndsWithADestructiveRemove()
    {
        var menu = _shell.TrackMenu(new TrackTarget(Make.Track("A"), QueueId: Guid.NewGuid()));
        Assert.Equal(["Play next", "Add to playlist", "Download", "Add to favourites", "—", "Go to Album", "Go to Artist", "—", "Don’t recommend this track", "—", "Remove from queue"], Labels(menu));
        Assert.True(menu[^1].Destructive);
    }

    [Fact]
    public void PlaylistRowMenuEndsWithRemoveFromPlaylist()
    {
        var menu = _shell.TrackMenu(new TrackTarget(Make.Track("A"), PlaylistId: Guid.NewGuid(), PlaylistTrackId: Guid.NewGuid()));
        Assert.Equal("Remove from playlist", menu[^1].Label);
        Assert.True(menu[^1].Destructive);
    }

    [Fact]
    public void TwoMainArtistsMakeGoToArtistASubmenu()
    {
        var t = Make.Track("A") with
        {
            Artists =
            [
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "One", Favorited = false, Role = ArtistRole.Main },
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Two", Favorited = false, Role = ArtistRole.Main },
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Guest", Favorited = false, Role = ArtistRole.Guest },
            ],
        };
        var go = _shell.TrackMenu(new TrackTarget(t)).Single(m => m.Label == "Go to Artist");
        Assert.Null(go.Pick);
        Assert.Equal(["One", "Two"], go.Children!.Select(c => c.Label));
    }

    private static ArtistWithRoleDto Role(string name, ArtistRole role = ArtistRole.Main) => new() { Id = Guid.NewGuid(), Name = name, Favorited = false, Role = role };
    private static SimpleArtistDto Plain(string name) => new() { Id = Guid.NewGuid(), Name = name, Favorited = false };

    [Fact]
    public void ACompilationTracksGoToArtistIsItsOwnArtistNeverVariousArtists()
    {
        var one = _shell.TrackMenu(new TrackTarget(Make.Track("A") with { Artists = [Role("Various Artists"), Role("Zero T")] })).Single(m => m.Label == "Go to Artist");
        Assert.NotNull(one.Pick);
        Assert.Null(one.Children);
        var two = _shell.TrackMenu(new TrackTarget(Make.Track("A") with { Artists = [Role("Various Artists"), Role("S.P.Y"), Role("Makoto")] })).Single(m => m.Label == "Go to Artist");
        Assert.Equal(["S.P.Y", "Makoto"], two.Children!.Select(c => c.Label));
        var none = _shell.TrackMenu(new TrackTarget(Make.Track("A") with { Artists = [Role("Various Artists")] }));
        Assert.Equal(["Play next", "Add to queue", "Start radio", "Add to playlist", "Download", "Add to favourites", "—", "Go to Album", "—", "Don’t recommend this track"], Labels(none));
    }

    [Fact]
    public void AnAlbumMenuNeverOffersVariousArtistsAndDropsGoToArtistWhenNoneRemain()
    {
        var mixed = _shell.AlbumMenu(new AlbumTarget(Guid.NewGuid(), "Comp", [Plain("Various Artists"), Plain("Zero T"), Plain("Whiney")], null));
        Assert.Equal(["Zero T", "Whiney"], mixed.Single(m => m.Label == "Go to Artist").Children!.Select(c => c.Label));
        var va = _shell.AlbumMenu(new AlbumTarget(Guid.NewGuid(), "Comp", [Plain("Various Artists")], null));
        Assert.DoesNotContain("Go to Artist", Labels(va));
        Assert.NotEqual("—", Labels(va)[^1]);
    }

    [Fact]
    public void ACompilationsAlbumMenuHasNoGoToArtist()
    {
        Assert.Equal(["Play next", "Add to queue", "Add to playlist", "Download", "Add to favourites"],
            Labels(_shell.AlbumMenu(new AlbumTarget(Guid.NewGuid(), "Comp", [Plain("Zero T"), Plain("Whiney")], null, Type: AlbumType.Compilation))));
        // More than 3 album artists counts as a compilation too (README 1e0920a).
        Assert.DoesNotContain("Go to Artist", Labels(_shell.AlbumMenu(new AlbumTarget(Guid.NewGuid(), "Four", [Plain("A"), Plain("B"), Plain("C"), Plain("D")], null, Type: AlbumType.Album))));
        var three = _shell.AlbumMenu(new AlbumTarget(Guid.NewGuid(), "Three", [Plain("A"), Plain("B"), Plain("C")], null, Type: AlbumType.Album));
        Assert.Equal(["A", "B", "C"], three.Single(m => m.Label == "Go to Artist").Children!.Select(c => c.Label));
    }

    [Fact]
    public void AnAlbumWithMoreThanThreeArtistsReadsVariousArtists()
    {
        SimpleAlbumDto Album(int n) => new()
        {
            Id = Guid.NewGuid(), Name = "X", ReleaseYear = 2020, Type = AlbumType.Album, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
            Artists = Enumerable.Range(1, n).Select(i => Plain($"A{i}")).ToList(),
        };
        Assert.Equal("A1, A2 & A3", Album(3).ArtistLine());
        Assert.Equal("Various Artists", Album(4).ArtistLine());
    }

    [Fact]
    public void FavouritedTrackOffersRemove()
    {
        var t = Make.Track("A") with { Favorited = true };
        Assert.Contains("Remove from favourites", Labels(_shell.TrackMenu(new TrackTarget(t))));
    }

    [Fact]
    public void ArtistAndPlaylistMenus()
    {
        Assert.Equal(["Play next", "Add to queue", "Download", "Add to favourites", "—", "Discography"], Labels(_shell.ArtistMenu(new ArtistTarget(Guid.NewGuid(), "X"))));
        var playlist = _shell.PlaylistMenu(new PlaylistTarget(Guid.NewGuid(), "P"));
        Assert.Equal(["Rename", "Add to queue", "Download", "—", "Delete playlist"], Labels(playlist));
        Assert.True(playlist[^1].Destructive);
    }

    [Fact]
    public void PlayNextThenUndoRestoresTheQueue()
    {
        var a = Make.Track("A");
        var b = Make.Track("B");
        _player.Play([new QueueItem(a, null), new QueueItem(b, null)]);
        var x = Make.Track("X");
        var y = Make.Track("Y");
        var ids = _player.PlayNext([new QueueItem(x, null), new QueueItem(y, null)]);
        Assert.Equal(["X", "Y", "B"], _player.UpNext.Select(q => q.Track.Title));
        _player.Remove(ids.ToHashSet());
        Assert.Equal(["B"], _player.UpNext.Select(q => q.Track.Title));
    }

    [Fact]
    public void AddToQueueAppendsAndStartsWhenNothingPlays()
    {
        var a = Make.Track("A");
        _player.Enqueue([new QueueItem(a, null)]);
        Assert.Equal("A", _player.Current?.Track.Title);
        _player.Enqueue([new QueueItem(Make.Track("B"), null)]);
        Assert.Equal(["B"], _player.UpNext.Select(q => q.Track.Title));
    }

    [Fact]
    public void QueueMenuPlayNextShowsAToastWhoseUndoRemovesIt()
    {
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null)]);
        var x = Make.Track("X");
        _shell.TrackMenu(new TrackTarget(x))[0].Pick!();
        Assert.Equal("Playing next", _shell.Toast?.Line);
        Assert.Equal(["X", "B"], _player.UpNext.Select(q => q.Track.Title));
        _shell.UndoToastCommand.Execute(null);
        Assert.Null(_shell.Toast);
        Assert.Equal(["B"], _player.UpNext.Select(q => q.Track.Title));
    }

    /// <summary>Linux QA: a computer that can't play adds nothing, so no "Playing next" toast replaces the banner;
    /// Play says it can't too; another device's queue gets the toast without Undo.</summary>
    [Fact]
    public void ACantPlayComputerShowsNoQueuedToastAndPlaySaysItCant()
    {
        _player.Play([new QueueItem(Make.Track("A"), null)]);
        _player.Paused = true; // the engine's word, as mpv's pause event
        var blocked = 0;
        _player.CantPlayHere = () => blocked++;
        _player.CanPlayHere = false;
        _shell.TrackMenu(new TrackTarget(Make.Track("X")))[0].Pick!();
        Assert.Null(_shell.Toast);
        Assert.Equal(1, blocked);
        _player.Toggle();
        Assert.Equal(2, blocked);

        var sent = new List<Coral.Desktop.Api.PlaybackCommandDto>();
        _player.Remote = sent.Add;
        _shell.TrackMenu(new TrackTarget(Make.Track("Y")))[0].Pick!();
        Assert.Equal("Playing next", _shell.Toast?.Line);
        Assert.False(_shell.Toast!.HasUndo);
        Assert.Single(sent);
    }

    [Fact]
    public void UpNextPanelRowsHaveTheQueueMenuAndPlayNextMovesThem()
    {
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null), new QueueItem(Make.Track("C"), null)]);
        _shell.NowPlaying.Refresh();
        var c = _shell.NowPlaying.UpNext.Single(r => r.Title == "C");
        var menu = _shell.TrackMenu(c.Target);
        Assert.Contains("Remove from queue", Labels(menu));
        Assert.Contains("Go to Album", Labels(menu));
        menu[0].Pick!(); // Play next
        Assert.Equal(["C", "B"], _player.UpNext.Select(q => q.Track.Title));
    }

    [Fact]
    public void DraggingInUpNextMovesRowsAndDropsSimilarTracksWhereTheyLand()
    {
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null), new QueueItem(Make.Track("C"), null), new QueueItem(Make.Track("D"), null)]);
        var np = _shell.NowPlaying;
        np.Refresh();
        Assert.Equal(["B", "C", "D"], np.UpNext.Select(r => r.Title));

        np.MoveUpNext(0, 3); // B to the end
        Assert.Equal(["C", "D", "B"], _player.UpNext.Select(q => q.Track.Title));
        np.Refresh();
        np.MoveUpNext(2, 0); // B back to the top
        Assert.Equal(["B", "C", "D"], _player.UpNext.Select(q => q.Track.Title));
        np.Refresh();
        np.MoveUpNext(1, 2); // C onto its own gap: nothing moves
        Assert.Equal(["B", "C", "D"], _player.UpNext.Select(q => q.Track.Title));

        np.InsertIntoUpNext(Make.Track("X"), 2); // between C and D
        Assert.Equal(["B", "C", "X", "D"], _player.UpNext.Select(q => q.Track.Title));
        np.Refresh();
        np.InsertIntoUpNext(Make.Track("Y"), 0);
        Assert.Equal(["Y", "B", "C", "X", "D"], _player.UpNext.Select(q => q.Track.Title));
    }
}
