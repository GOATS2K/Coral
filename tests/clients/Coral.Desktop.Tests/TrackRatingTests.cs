using System.Net;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static Coral.Desktop.Tests.FakeHubData;

namespace Coral.Desktop.Tests;

/// <summary>Like and Dislike (plan 323): which tracks can be rated, for which seed, and what the server is sent.</summary>
[Collection(nameof(Snapshots))]
public class TrackRatingTests
{
    private readonly Player _player;
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();
    private readonly SimpleTrackDto _seed = Make.Track("Seed");
    private readonly List<SimpleTrackDto> _recs = Enumerable.Range(1, 4).Select(i => Make.Track($"Like {i}")).ToList();

    public TrackRatingTests()
    {
        _player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-rating-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
        Recommends(_seed, _recs);
    }

    private NowPlayingViewModel Now => _shell.NowPlaying;

    private void Recommends(SimpleTrackDto seed, IReadOnlyList<SimpleTrackDto> recs) =>
        _api.RecommendationsForTrack(seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(recs));

    private void ServerHas(Guid? seedTrackId, Guid? playlistId, params (SimpleTrackDto Track, TrackRatingValue Rating)[] ratings) =>
        _api.TrackRatings(seedTrackId, playlistId, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<TrackRatingDto>>(
            ratings.Select(r => new TrackRatingDto { Track = r.Track, Rating = r.Rating, Source = TrackRatingSource.MoreLikeThis, RatedAt = DateTimeOffset.UtcNow }).ToList()));

    private static IReadOnlyList<string> Labels(IReadOnlyList<MenuEntry> menu) => menu.Select(m => m.IsSeparator ? "—" : m.Label).ToList();

    /// <summary>Plays the seed alone (an album track), so More like this is the seed's list.</summary>
    private void PlaySeed() => _player.Play([new QueueItem(_seed, null)], 0, new PlaybackContext(PlaybackContextKind.Album, _seed.Album.Id));

    private Task Received(TrackRatingValue value, TrackRatingSource source, Guid track, Guid? seed = null, Guid? playlist = null) =>
        _api.Received(1).RateTrack(track, Arg.Is<SetTrackRatingDto>(d => d.Rating == value && d.Source == source && d.SeedTrackId == seed && d.PlaylistId == playlist),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task AMoreLikeThisClickIsRatedChangedAndCleared()
    {
        PlaySeed();
        Assert.False(Now.CanRate);
        _player.PlayRecommendation(_recs[1], null);

        Assert.True(Now.CanRate);
        Assert.Equal(new RateContext(TrackRatingSource.MoreLikeThis, SeedTrackId: _seed.Id), Now.PlayingRate);
        Assert.Null(Now.Rating);

        await Now.LikeCommand.ExecuteAsync(null);
        await Received(TrackRatingValue.Up, TrackRatingSource.MoreLikeThis, _recs[1].Id, _seed.Id);
        Assert.True(Now.Liked);

        await Now.DislikeCommand.ExecuteAsync(null);
        await Received(TrackRatingValue.Down, TrackRatingSource.MoreLikeThis, _recs[1].Id, _seed.Id);
        Assert.True(Now.Disliked);
        Assert.False(Now.Liked);

        // Dislike again clears it.
        await Now.DislikeCommand.ExecuteAsync(null);
        await _api.Received(1).ClearTrackRating(_recs[1].Id, _seed.Id, null, Arg.Any<CancellationToken>());
        Assert.Null(Now.Rating);
        // The buttons' clicks show no toast (the web's either).
        Assert.Null(_shell.Toast);
    }

    [Fact]
    public void AnAutoplayItemIsRatedAsAutoplayForItsSeed()
    {
        _player.Autoplay = true;
        PlaySeed();
        var auto = _player.Queue[1];
        Assert.True(auto.Auto);
        Assert.Equal(new RateSeed(_seed.Id, TrackRatingSource.Autoplay), auto.Seed);

        _player.Jump(1);
        Assert.Equal(new RateContext(TrackRatingSource.Autoplay, SeedTrackId: _seed.Id), Now.PlayingRate);
    }

    [Fact]
    public async Task ARadioTrackIsRatedForTheRadiosFirstTrackButTheFirstTrackIsNot()
    {
        _api.RadioForTrack(_seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([_seed, .. _recs]));
        await _shell.StartRadio(_seed);

        Assert.Equal(_seed.Id, _player.Current?.Track.Id);
        Assert.False(Now.CanRate);
        _player.Jump(2);
        Assert.Equal(new RateContext(TrackRatingSource.Radio, SeedTrackId: _seed.Id), Now.PlayingRate);
        await Now.LikeCommand.ExecuteAsync(null);
        await Received(TrackRatingValue.Up, TrackRatingSource.Radio, _recs[1].Id, _seed.Id);
    }

    [Fact]
    public void AlbumAndPlaylistTracksCantBeRated()
    {
        PlaySeed();
        Assert.False(Now.CanRate);
        Assert.Null(Now.PlayingRate);

        var playlist = Guid.NewGuid();
        _player.Play([new QueueItem(_recs[0], null, Playlist: playlist), new QueueItem(_recs[1], null, Playlist: playlist)], 1,
            new PlaybackContext(PlaybackContextKind.Playlist, playlist));
        Assert.False(Now.CanRate);
        // A library row's menu has no Like or Dislike.
        Assert.DoesNotContain("Like", Labels(_shell.TrackMenu(new TrackTarget(_recs[1]))));
    }

    [Fact]
    public void EachRecommendationTakesTheSeedWhoseListRanksItBest()
    {
        var a = Make.Track("A");
        var b = Make.Track("B");
        var x = Make.Track("X");
        var y = Make.Track("Y");
        var z = Make.Track("Z");
        Recommends(a, [x, z, y]);
        Recommends(b, [y, z]);
        _player.Play([new QueueItem(a, null), new QueueItem(b, null)]);

        Assert.Equal(a.Id, _player.SeedFor(x.Id));
        Assert.Equal(b.Id, _player.SeedFor(y.Id));
        // Second in both lists: the newest queued track wins.
        Assert.Equal(b.Id, _player.SeedFor(z.Id));
        _player.PlayRecommendation(x, null);
        Assert.Equal(new RateContext(TrackRatingSource.MoreLikeThis, SeedTrackId: a.Id), Now.PlayingRate);
    }

    [Fact]
    public async Task AFailedSaveBringsTheOldRatingBack()
    {
        PlaySeed();
        _player.PlayRecommendation(_recs[0], null);
        await Now.LikeCommand.ExecuteAsync(null);
        _api.RateTrack(Arg.Any<Guid>(), Arg.Any<SetTrackRatingDto>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, HttpStatusCode.InternalServerError));

        await Now.DislikeCommand.ExecuteAsync(null);

        Assert.True(Now.Liked);
        Assert.Equal("Can’t save your rating. Try again.", _shell.Toast?.Text);
    }

    [Fact]
    public async Task SavedRatingsShowWhenTheirSeedLoads()
    {
        ServerHas(_seed.Id, null, (_recs[2], TrackRatingValue.Down));
        PlaySeed();
        _player.PlayRecommendation(_recs[2], null);

        Assert.True(Now.Disliked);
        await _api.Received(1).TrackRatings(_seed.Id, null, Arg.Any<CancellationToken>());
        // Once per seed: playing another of its tracks asks no more.
        _player.PlayRecommendation(_recs[3], null);
        await _api.Received(1).TrackRatings(_seed.Id, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MoreLikeThisRowMenusLikeDislikeAndRemove()
    {
        PlaySeed();
        var row = Now.MoreLikeThis.Single(r => r.Track.Id == _recs[1].Id);
        var menu = _shell.TrackMenu(row.Target);
        Assert.Equal(["—", "Like", "Dislike", "Track details", "Don’t recommend this track"], Labels(menu).TakeLast(5));
        Assert.DoesNotContain(menu, e => e.Filled);

        menu.Single(e => e.Label == "Like").Pick!();
        await Received(TrackRatingValue.Up, TrackRatingSource.MoreLikeThis, _recs[1].Id, _seed.Id);
        Assert.Equal($"Coral will recommend more tracks like {_recs[1].Title}", _shell.Toast?.Text);
        Assert.Equal(_shell.AlbumArt(_recs[1].Album.Id), _shell.Toast?.Cover);

        // Reopened: Like is the filled one. Choosing it again removes the rating.
        menu = _shell.TrackMenu(row.Target);
        Assert.True(menu.Single(e => e.Label == "Like").Filled);
        Assert.False(menu.Single(e => e.Label == "Dislike").Filled);
        menu.Single(e => e.Label == "Like").Pick!();
        await _api.Received(1).ClearTrackRating(_recs[1].Id, _seed.Id, null, Arg.Any<CancellationToken>());
        Assert.Equal("Rating removed", _shell.Toast?.Text);

        _shell.TrackMenu(row.Target).Single(e => e.Label == "Dislike").Pick!();
        await Received(TrackRatingValue.Down, TrackRatingSource.MoreLikeThis, _recs[1].Id, _seed.Id);
        Assert.Equal($"Coral will recommend fewer tracks like {_recs[1].Title}", _shell.Toast?.Text);
    }

    [Fact]
    public async Task PlaylistPageRowsRateForThePlaylist()
    {
        var id = Guid.NewGuid();
        var inside = Make.Track("In");
        _api.Playlist(id, Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = id, Name = "Late night rollers", Description = "", TrackCount = 1, DurationInSeconds = 200, Artworks = [],
            CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = [new PlaylistTrackDto { Id = Guid.NewGuid(), Position = 0, AddedAt = DateTimeOffset.UnixEpoch, Track = inside }],
        });
        _api.RecommendationsForPlaylist(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(_recs));
        ServerHas(null, id, (_recs[0], TrackRatingValue.Up));
        var page = new PlaylistPageViewModel(_shell, id, "Late night rollers");
        await page.EnsureLoaded();
        await page.Extras;

        var target = page.MoreLikeThis[0].Row.Target;
        Assert.Equal(new RateContext(TrackRatingSource.PlaylistRecommendations, PlaylistId: id), target.Rate);
        Assert.True(_shell.TrackMenu(target).Single(e => e.Label == "Like").Filled);

        _shell.TrackMenu(page.MoreLikeThis[1].Row.Target).Single(e => e.Label == "Dislike").Pick!();
        await Received(TrackRatingValue.Down, TrackRatingSource.PlaylistRecommendations, _recs[1].Id, playlist: id);
        // The playlist's own tracks have none.
        Assert.DoesNotContain("Like", Labels(_shell.TrackMenu(page.Tracks[0].Target)));
    }

    [Fact]
    public async Task OfflineNothingIsSentAndTheToastSaysWhy()
    {
        PlaySeed();
        _player.PlayRecommendation(_recs[0], null);
        _shell.Offline = true;
        Assert.True(Now.RateGreyed);
        Assert.True(_shell.TrackMenu(new TrackTarget(_recs[1], Rate: Now.PlayingRate)).Single(e => e.Label == "Like").Greyed);

        await Now.LikeCommand.ExecuteAsync(null);

        await _api.DidNotReceive().RateTrack(Arg.Any<Guid>(), Arg.Any<SetTrackRatingDto>(), Arg.Any<CancellationToken>());
        Assert.Null(Now.Rating);
        Assert.Equal("You’re offline", _shell.Toast?.Text);
    }

    [Fact]
    public async Task SigningOutForgetsTheRatings()
    {
        PlaySeed();
        _player.PlayRecommendation(_recs[0], null);
        await Now.LikeCommand.ExecuteAsync(null);
        var c = Now.PlayingRate!;
        _shell.SignOut();
        Assert.Null(_shell.RatingFor(_recs[0].Id, c));
    }

    // MARK: Play on

    private static void Run(Task task)
    {
        while (!task.IsCompleted) Dispatcher.UIThread.RunJobs();
        task.GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void ReportsCarryTheSeedOfARecommendedItem()
    {
        var api = Make.Api();
        Recommends(api, _seed, _recs);
        var player = new Player(new FakeEngine { LoadsFiles = true }, () => api) { Autoplay = false };
        _ = player.Run();
        var remote = new RemoteControl(player);
        var hub = new FakeHub { Snapshot = Snapshot([Device(Guid.NewGuid(), "satellite", PlaybackDeviceKind.Desktop)], null) };
        var me = hub.Snapshot.Devices[0].Id;
        Run(remote.Connect(hub, me));
        try
        {
            player.Play([new QueueItem(_seed, null)]);
            player.PlayRecommendation(_recs[0], null);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!(hub.Queues.Count > 0 && hub.Queues[^1].Count == 2) && clock.Elapsed < TimeSpan.FromSeconds(5)) Dispatcher.UIThread.RunJobs();
            Assert.Equal([null, _seed.Id], hub.Queues[^1].Select(q => q.SeedTrackId));
        }
        finally
        {
            Run(remote.Disconnect());
        }
    }

    [AvaloniaFact]
    public void AMirroredItemWithASeedCanBeRatedHere()
    {
        var phone = Guid.NewGuid();
        var me = Guid.NewGuid();
        var player = new Player(new FakeEngine(), Make.Api) { Autoplay = false };
        var items = new[]
        {
            new QueueItem(_seed, null),
            new QueueItem(_recs[0], null, Auto: true, Seed: new RateSeed(_seed.Id, TrackRatingSource.Autoplay)),
        };
        var hub = new FakeHub
        {
            Snapshot = Snapshot([Device(me, "satellite", PlaybackDeviceKind.Desktop), Device(phone, "iPhone", PlaybackDeviceKind.Phone, active: true)],
                State(5, phone, items[1].Id, playing: true), Queue(items)),
        };
        var remote = new RemoteControl(player);
        Run(remote.Connect(hub, me));
        try
        {
            Assert.Equal(items[1].Id, player.Current?.Id);
            Assert.Equal(new RateSeed(_seed.Id, TrackRatingSource.Autoplay), player.PlayingSeed);
        }
        finally
        {
            Run(remote.Disconnect());
        }
    }

    private static void Recommends(ICoralApi api, SimpleTrackDto seed, IReadOnlyList<SimpleTrackDto> recs) =>
        api.RecommendationsForTrack(seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(recs));
}
