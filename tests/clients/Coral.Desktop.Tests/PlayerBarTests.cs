using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Player bar links and ··· menu, and the rule that a server on this computer offers no downloads.</summary>
public class PlayerBarTests
{
    private readonly FakeEngine _engine = new();
    private readonly Player _player;
    private readonly ShellViewModel _shell;

    public PlayerBarTests()
    {
        _player = new Player(_engine, () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-playerbar-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = Make.Api(),
        };
    }

    private static IReadOnlyList<string> Labels(IReadOnlyList<MenuEntry> menu) =>
        menu.Select(m => m.IsSeparator ? "—" : m.IsHeader ? $"[{m.Label}]" : m.Label).ToList();

    private static SimpleTrackDto Featuring() => Make.Track("Lil Souljah (feat. Slay)", artist: "Lenzman") with
    {
        Album = new SimpleTrackAlbumDto { Id = Guid.NewGuid(), Name = "A Little While Longer" },
        Artists =
        [
            new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Lenzman", Favorited = false, Role = ArtistRole.Main },
            new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Slay", Favorited = false, Role = ArtistRole.Guest },
        ],
    };

    [Fact]
    public void MenuHasThePlayerBarRows()
    {
        var t = Featuring();
        var menu = _shell.PlayerBarMenu(t with { Artists = [t.Artists[1], t.Artists[0]] }); // the API's order: Guest first
        Assert.Equal(
        [
            "Add to queue", "Add to playlist", "Download", "—", "Go to album", "Add to favourites", "Track details",
            "Don’t recommend this track", "—", "[Artists]", "Lenzman", "Slay",
        ], Labels(menu));
        Assert.DoesNotContain("Play next", Labels(menu));
        Assert.Equal("A Little While Longer", menu.Single(m => m.Label == "Go to album").Detail);
        Assert.Equal(["Main", "Featured"], menu.SkipWhile(m => !m.IsHeader).Skip(1).Select(m => m.Detail));
        Assert.Null(menu.Single(m => m.IsHeader).Pick);
    }

    [Fact]
    public void ServerOnThisComputerHasNoDownloads()
    {
        Assert.True(_shell.HasDownloads);
        var local = Make.Api();
        local.Base.Returns(new Uri("http://127.0.0.1:5031/"));
        _shell.Api = local;
        Assert.False(_shell.HasDownloads);
        Assert.DoesNotContain("Download", Labels(_shell.PlayerBarMenu(Featuring())));
        Assert.DoesNotContain("Download", Labels(_shell.TrackMenu(new TrackTarget(Featuring()))));
    }

    [Theory]
    [InlineData("http://localhost:5031/", true)]
    [InlineData("http://127.0.0.1:5031/", true)]
    [InlineData("http://127.4.5.6/", true)]
    [InlineData("http://[::1]:5031/", true)]
    [InlineData("http://192.168.1.20:5031/", true)] // one of this computer's own addresses (below)
    [InlineData("http://192.168.1.21:5031/", false)]
    [InlineData("http://203.0.113.5:5031/", false)]
    public void LocalServerByAddress(string url, bool local) =>
        Assert.Equal(local, LocalServer.IsLocal(new Uri(url), [IPAddress.Parse("192.168.1.20")]));

    [Fact]
    public void LocalServerByMachineName()
    {
        Assert.True(LocalServer.IsLocal(new Uri($"http://{Environment.MachineName.ToLowerInvariant()}:5031/"), []));
        Assert.True(LocalServer.IsLocal(new Uri($"http://{Environment.MachineName}.local:5031/"), []));
        Assert.False(LocalServer.IsLocal(new Uri("http://saturn-nas.example:5031/"), []));
    }

    [Fact]
    public void TitleOpensWherePlaybackStartedAndNamesIt()
    {
        var t = Featuring();
        _shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Album, t.Album.Id));
        Assert.Equal("Playing from A Little While Longer", _shell.NowPlaying.PlayingFromTip);

        _shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Favourites, Guid.Empty));
        Assert.Equal("Playing from Favourites", _shell.NowPlaying.PlayingFromTip);
        _shell.NowPlaying.OpenPlayingFromCommand.Execute(null);
        Assert.IsType<FavouritesPageViewModel>(_shell.CurrentPage);

        var artist = t.Artists[0];
        _shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Artist, artist.Id, artist.Name));
        Assert.Equal("Playing from Lenzman", _shell.NowPlaying.PlayingFromTip);

        // An artist the track doesn't credit: still opens, no tooltip.
        var other = Guid.NewGuid();
        _shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Artist, other, "DJ Marky"));
        Assert.Null(_shell.NowPlaying.PlayingFromTip);
        _shell.NowPlaying.OpenPlayingFromCommand.Execute(null);
        Assert.Equal(other, Assert.IsType<ArtistPageViewModel>(_shell.CurrentPage).Id);

        _shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, "lenzman"));
        Assert.Equal("Playing from “lenzman”", _shell.NowPlaying.PlayingFromTip);
    }

    [Fact]
    public void GonePlaylistOrNoContextFallsBackToTheAlbumWithoutATooltip()
    {
        var t = Featuring();
        _shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Playlist, Guid.NewGuid()));
        Assert.Null(_shell.NowPlaying.PlayingFromTip);
        _shell.NowPlaying.OpenPlayingFromCommand.Execute(null);
        Assert.Equal(t.Album.Id, Assert.IsType<AlbumPageViewModel>(_shell.CurrentPage).Id);

        _shell.Play([t], 0, null);
        Assert.Null(_shell.NowPlaying.PlayingFromTip);
    }

    [Fact]
    public void ArtistLineIsOneLinkPerMainArtist()
    {
        var t = Make.Track("A") with
        {
            Artists =
            [
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "DJ Marky", Favorited = false, Role = ArtistRole.Main },
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Pola", Favorited = false, Role = ArtistRole.Main },
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Bryson", Favorited = false, Role = ArtistRole.Main },
                new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = "Guest", Favorited = false, Role = ArtistRole.Guest },
            ],
        };
        _shell.Play([t], 0, null);
        var links = _shell.NowPlaying.ArtistLinks;
        Assert.Equal("DJ Marky, Pola & Bryson", string.Concat(links.Select(l => l.Before + l.Name)));
        links[1].OpenCommand.Execute(null);
        Assert.Equal("Pola", Assert.IsType<ArtistPageViewModel>(_shell.CurrentPage).Name);
    }

    [Fact]
    public void OpenPlaylistLightsItsSidebarRow()
    {
        SidebarPlaylist Row(string name) => new(new PlaylistSummaryDto
        {
            Id = Guid.NewGuid(), Name = name, Description = "", TrackCount = 0, DurationInSeconds = 0, Artworks = [],
            CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now,
        }, []);
        var a = Row("A");
        var b = Row("B");
        _shell.Playlists.Add(a);
        _shell.Playlists.Add(b);
        _shell.OpenPlaylist(b.Playlist.Id, "B");
        Assert.Equal([false, true], _shell.Playlists.Select(p => p.IsActive));
        Assert.Equal(NavSection.None, _shell.Section);
        _shell.GoHomeCommand.Execute(null);
        Assert.False(b.IsActive);
    }

    [Fact]
    public void NewContextsRoundTripThroughTheHub()
    {
        PlaybackContext[] contexts =
        [
            new(PlaybackContextKind.Artist, Guid.NewGuid(), "Lenzman"),
            new(PlaybackContextKind.Favourites, Guid.Empty),
            new(PlaybackContextKind.Tracks, Guid.Empty),
            new(PlaybackContextKind.Search, Guid.Empty, "lenzman"),
        ];
        foreach (var c in contexts) Assert.Equal(c, Player.FromHub(Player.Hub(c)));
    }

    /// <summary>After sign-out the next user must not see the last track and queue in the bar.</summary>
    [Fact]
    public void SigningOutLeavesNothingOfTheLastUsersListening()
    {
        _player.Play([new QueueItem(Make.Track("Disc 2 Track 1"), null), new QueueItem(Make.Track("Next"), null)],
            context: new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Pause(false));
        _player.Handle(new EngineEvent.TimePos(42));
        _shell.IsAdmin = true;

        _shell.SignOut();

        Assert.Null(_player.Current);
        Assert.Empty(_player.Queue);
        Assert.Null(_player.Context);
        Assert.True(_player.Paused);
        Assert.Equal(0, _player.Position);
        Assert.Empty(_player.Recommendations);
        Assert.Contains("stop", _engine.Calls);
        Assert.False(_shell.NowPlaying.HasTrack);
        Assert.False(_shell.IsAdmin);
        Assert.Equal("", _shell.Username);
    }
}
