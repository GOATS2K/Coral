using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// W20 More like this on the playlist page (plan 98), and the player rules it shares with iOS: More like this seeds
/// from the queue whatever it was started from, and a playlist-page row plays as a one-track queue named after it.
/// </summary>
public class PlaylistMoreLikeThisTests
{
    private readonly Player _player;
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();
    private readonly Guid _id = Guid.NewGuid();

    public PlaylistMoreLikeThisTests()
    {
        _player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-playlist-recs-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static PlaylistDto Playlist(Guid id, IReadOnlyList<SimpleTrackDto> tracks) => new()
    {
        Id = id, Name = "Late night rollers", Description = "", TrackCount = tracks.Count, DurationInSeconds = tracks.Sum(t => t.DurationInSeconds),
        Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
        Tracks = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
    };

    private static List<SimpleTrackDto> Tracks(string prefix, int n) => Enumerable.Range(1, n).Select(i => Make.Track($"{prefix} {i}")).ToList();

    private List<SimpleTrackDto> Given(int inPlaylist, int recommended)
    {
        var tracks = Tracks("In", inPlaylist);
        _api.Playlist(_id, Arg.Any<CancellationToken>()).Returns(Playlist(_id, tracks));
        var recs = Tracks("Like", recommended);
        _api.RecommendationsForPlaylist(_id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(recs));
        return recs;
    }

    private async Task<PlaylistPageViewModel> Open()
    {
        var page = new PlaylistPageViewModel(_shell, _id, "Late night rollers");
        await page.EnsureLoaded();
        await page.Extras;
        return page;
    }

    [Fact]
    public async Task ShowsTenThenShowMoreAddsTenUpToFifty()
    {
        var recs = Given(3, 60);
        var page = await Open();

        Assert.True(page.ShowRecommendations);
        Assert.Equal(recs.Take(10).Select(t => t.Id), page.MoreLikeThis.Select(r => r.Track.Id));
        Assert.True(page.CanShowMore);
        for (var i = 0; i < 4; i++) page.ShowMoreCommand.Execute(null);
        Assert.Equal(50, page.MoreLikeThis.Count);
        Assert.False(page.CanShowMore);
        Assert.False(page.NoMoreLikeThis);
    }

    [Fact]
    public async Task AHiddenTrackLeavesThePlaylistPagesMoreLikeThis()
    {
        var recs = Given(3, 12);
        var page = await Open();
        _shell.Navigate(page);
        await _shell.HideFromRecommendations(recs[1]);
        Assert.Equal(10, page.MoreLikeThis.Count);
        Assert.DoesNotContain(page.MoreLikeThis, r => r.Track.Id == recs[1].Id);
        Assert.Equal(recs[10].Id, page.MoreLikeThis[^1].Track.Id);
    }

    [Fact]
    public async Task TheTracksCountAsLoadedBeforeMoreLikeThisArrives()
    {
        Given(2, 0);
        var later = new TaskCompletionSource<IReadOnlyList<SimpleTrackDto>>();
        _api.RecommendationsForPlaylist(_id, Arg.Any<CancellationToken>()).Returns(later.Task);
        var page = new PlaylistPageViewModel(_shell, _id, "Late night rollers");
        await page.EnsureLoaded();
        Assert.Equal(2, page.Tracks.Count);
        Assert.False(page.ShowRecommendations);

        later.SetResult(Tracks("Like", 3));
        await page.Extras;
        Assert.True(page.ShowRecommendations);
        Assert.Equal(3, page.MoreLikeThis.Count);
        Assert.False(page.CanShowMore);
    }

    [Fact]
    public async Task NoRecommendationsSaysSo()
    {
        Given(2, 0);
        var page = await Open();
        Assert.True(page.ShowRecommendations);
        Assert.True(page.NoMoreLikeThis);
        Assert.False(page.HasMoreLikeThis);
    }

    [Fact]
    public async Task AnEmptyPlaylistNeverAsks()
    {
        Given(0, 5);
        var page = await Open();
        Assert.False(page.ShowRecommendations);
        await _api.DidNotReceive().RecommendationsForPlaylist(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OfflineHidesItAndDoesNotAsk()
    {
        Given(2, 5);
        _shell.Offline = true;
        var page = await Open();
        Assert.False(page.ShowRecommendations);
        await _api.DidNotReceive().RecommendationsForPlaylist(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GoingOfflineHidesALoadedList()
    {
        Given(2, 5);
        var page = await Open();
        Assert.True(page.ShowRecommendations);
        _shell.Offline = true;
        Assert.False(page.ShowRecommendations);
        Assert.False(page.NoMoreLikeThis);
    }

    [Fact]
    public async Task AFailedRequestHidesTheSection()
    {
        Given(2, 0);
        _api.RecommendationsForPlaylist(_id, Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<SimpleTrackDto>>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.InternalServerError));
        var page = await Open();
        Assert.False(page.ShowRecommendations);
        Assert.False(page.NoMoreLikeThis);
    }

    [Fact]
    public async Task PlusAddsTheTrackAndThePageShowsIt()
    {
        var recs = Given(2, 5);
        var page = await Open();
        var row = page.MoreLikeThis[1];
        var after = Playlist(_id, [.. page.Tracks.Select(t => t.Track), row.Track]);
        _api.AddToPlaylist(_id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(after);
        // The sidebar reloads too (its mosaic and count).
        _api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>([]));
        _api.Me(Arg.Any<CancellationToken>()).Returns<Task<UserDto>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));

        await row.AddCommand.ExecuteAsync(null);

        await _api.Received(1).AddToPlaylist(_id, Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { recs[1].Id })), Arg.Any<CancellationToken>());
        Assert.True(row.Added);
        Assert.Equal($"{row.Track.Title} added", row.AddLabel);
        Assert.Equal(3, page.Tracks.Count);
        Assert.Equal(row.Track.Id, page.Tracks[2].Track.Id);
        Assert.StartsWith("Playlist · 3 tracks", page.Details);
        // The ✓ row stays in the list until refresh.
        Assert.Contains(row, page.MoreLikeThis);

        // A second click does nothing more.
        await row.AddCommand.ExecuteAsync(null);
        await _api.Received(1).AddToPlaylist(_id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFailedAddKeepsThePlus()
    {
        Given(2, 5);
        var page = await Open();
        _api.AddToPlaylist(_id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<PlaylistDto>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.BadRequest));
        var row = page.MoreLikeThis[0];

        await row.AddCommand.ExecuteAsync(null);

        Assert.False(row.Added);
        Assert.Equal($"Add {row.Track.Title} to this playlist", row.AddLabel);
        Assert.Equal(2, page.Tracks.Count);
    }

    [Fact]
    public async Task RefreshAsksAgainClearsChecksAndGoesBackToTen()
    {
        Given(2, 30);
        var page = await Open();
        page.ShowMoreCommand.Execute(null);
        Assert.Equal(20, page.MoreLikeThis.Count);
        page.MoreLikeThis[0].Added = true;

        var fresh = Tracks("Fresh", 30);
        _api.RecommendationsForPlaylist(_id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(fresh));
        await page.RefreshRecommendationsCommand.ExecuteAsync(null);

        await _api.Received(2).RecommendationsForPlaylist(_id, Arg.Any<CancellationToken>());
        Assert.Equal(fresh.Take(10).Select(t => t.Id), page.MoreLikeThis.Select(r => r.Track.Id));
        Assert.All(page.MoreLikeThis, r => Assert.False(r.Added));
    }

    [Fact]
    public async Task AReloadKeepsTheListAndItsChecks()
    {
        Given(2, 5);
        var page = await Open();
        page.MoreLikeThis[0].Added = true;
        await page.Reload();
        await page.Extras;
        await _api.Received(1).RecommendationsForPlaylist(_id, Arg.Any<CancellationToken>());
        Assert.True(page.MoreLikeThis[0].Added);
    }

    [Fact]
    public async Task ARowPlaysAsAOneTrackQueueNamedAfterThePlaylist()
    {
        var recs = Given(3, 5);
        var page = await Open();
        _player.Play(page.Tracks.Select(t => new QueueItem(t.Track, null, Playlist: _id)).ToList(), 0, new PlaybackContext(PlaybackContextKind.Playlist, _id));

        page.MoreLikeThis[2].Row.PlayCommand.Execute(null);

        Assert.Equal(recs[2].Id, Assert.Single(_player.Queue).Track.Id);
        Assert.Null(_player.Queue[0].Playlist);
        Assert.Equal(new PlaybackContext(PlaybackContextKind.Other, Guid.Empty, "Late night rollers"), _player.Context);
        Assert.False(page.ShowsPause);
        // What other devices get, as iOS sends it: Other with the playlist's name.
        var hub = Player.Hub(_player.Context);
        Assert.Equal(new PlaybackContextDto(HubContextKind.Other, null, "Late night rollers"), hub);
        Assert.Equal(_player.Context, Player.FromHub(hub));
        // No page to open, so no "Playing from".
        Assert.Null(_shell.PlayingFromPlace());
        page.PlayerChanged(); // what the shell calls on its current page
        Assert.True(page.MoreLikeThis[2].Row.IsPlaying);
    }

    [Fact]
    public void ANamelessOtherFromAnotherDeviceStaysNull()
    {
        Assert.Null(Player.FromHub(new PlaybackContextDto(HubContextKind.Other, Guid.NewGuid())));
        Assert.Null(Player.FromHub(new PlaybackContextDto(HubContextKind.Other, null, "")));
        // This app's Queue context still goes out as a nameless Other.
        var queue = Guid.NewGuid();
        Assert.Equal(new PlaybackContextDto(HubContextKind.Other, queue), Player.Hub(new PlaybackContext(PlaybackContextKind.Queue, queue)));
    }

    // MARK: The player's More like this, as on iOS (Player.swift reseed)

    private void Recommends(SimpleTrackDto seed, IReadOnlyList<SimpleTrackDto> recs) =>
        _api.RecommendationsForTrack(seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(recs));

    [Fact]
    public void PlayingAPlaylistSeedsMoreLikeThisFromItsLastTenTracks()
    {
        var tracks = Tracks("In", 12);
        var other = Tracks("Like", 3);
        // Every track recommends a playlist track and the others; the first two (not among the last 10) recommend "Old".
        var old = Make.Track("Old");
        for (var i = 0; i < tracks.Count; i++) Recommends(tracks[i], i < 2 ? [old] : [tracks[0], .. other]);

        _player.Play(tracks.Select(t => new QueueItem(t, null, Playlist: _id)).ToList(), 0, new PlaybackContext(PlaybackContextKind.Playlist, _id));

        Assert.True(_player.RecommendationsLoaded);
        Assert.Equal(other.Select(t => t.Id), _player.Recommendations.Select(t => t.Id));
        for (var i = 2; i < 12; i++) _api.Received(1).RecommendationsForTrack(tracks[i].Id, Arg.Any<CancellationToken>());
        _api.DidNotReceive().RecommendationsForTrack(tracks[0].Id, Arg.Any<CancellationToken>());
        Assert.Contains(_shell.NowPlaying.MoreLikeThis, r => r.Track.Id == other[0].Id);
    }

    [Fact]
    public void ThePlayerShowsTenThenTenMoreUpToNinety()
    {
        var seed = Make.Track("Seed");
        Recommends(seed, Tracks("Like", 120));
        _player.Play([new QueueItem(seed, null, Playlist: _id)], 0, new PlaybackContext(PlaybackContextKind.Playlist, _id));

        Assert.Equal(10, _player.ShownRecommendations.Count);
        for (var i = 0; i < 10; i++) _player.ShowMoreRecommendations();
        Assert.Equal(Player.RecommendationsMax, _player.ShownRecommendations.Count);
        Assert.False(_player.CanShowMore);
    }

    [Fact]
    public void ATappedRecommendationPlaysNextAndLeavesUpNext()
    {
        var tracks = Tracks("In", 3);
        var pick = Make.Track("Pick");
        _player.Play(tracks.Select(t => new QueueItem(t, null, Playlist: _id)).ToList(), 0, new PlaybackContext(PlaybackContextKind.Playlist, _id));

        _player.PlayRecommendation(pick, null);

        Assert.Equal(pick.Id, _player.Current?.Track.Id);
        Assert.Equal(tracks.Select(t => t.Id), _player.Queue.Where(q => !q.Auto).Select(q => q.Track.Id));
        Assert.Equal(new PlaybackContext(PlaybackContextKind.Playlist, _id), _player.Context);
    }

    [Fact]
    public async Task APlaylistPageRowReseedsThePlayerFromThatTrack()
    {
        var recs = Given(2, 3);
        var next = Tracks("Next", 2);
        Recommends(recs[0], next);
        var page = await Open();

        page.MoreLikeThis[0].Row.PlayCommand.Execute(null);

        _ = _api.Received(1).RecommendationsForTrack(recs[0].Id, Arg.Any<CancellationToken>());
        Assert.Equal(next.Select(t => t.Id), _player.Recommendations.Select(t => t.Id));
    }
}
