using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The recommendation seed each play sends with POST api/history/plays (task 400, the fields of #399): seedTrackId for
/// More like this, autoplay and a track radio, seedPlaylistId for a playlist's suggestions, never both.
/// </summary>
[Collection(nameof(Snapshots))]
public class PlaySeedTests
{
    private readonly ICoralApi _api = Make.Api();
    private readonly Player _player;
    private readonly ShellViewModel _shell;

    public PlaySeedTests()
    {
        _player = new Player(new FakeEngine(), () => _api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-play-seed-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
        // A row asks this store, shared by all tests, if it can play: another test may have left an offline one.
        DownloadStore.Current = _shell.Downloads;
    }

    private List<LogPlayRequest> Logs => _api.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ICoralApi.LogPlay))
        .Select(c => (LogPlayRequest)c.GetArguments()[0]!).ToList();

    private void Loaded() => _player.Handle(new EngineEvent.FileLoaded());

    [Fact]
    public void AnAlbumPlaySendsNoSeed()
    {
        var album = Guid.NewGuid();
        _player.Play([Make.Track("One", album), Make.Track("Two", album)], _ => null, 0, new PlaybackContext(PlaybackContextKind.Album, album));
        Loaded();

        var log = Assert.Single(Logs);
        Assert.Null(log.SeedTrackId);
        Assert.Null(log.SeedPlaylistId);
    }

    [Fact]
    public void AMoreLikeThisClickSendsThePlayingTrackAsItsSeed()
    {
        var playing = Make.Track("Playing");
        var picked = Make.Track("Picked");
        _player.Play([playing], _ => null);
        Loaded();

        _player.PlayRecommendation(picked, null);
        Loaded();

        Assert.Equal([playing.Id, picked.Id], Logs.Select(l => l.TrackId));
        Assert.Null(Logs[0].SeedTrackId);
        Assert.Equal(playing.Id, Logs[1].SeedTrackId);
        Assert.Null(Logs[1].SeedPlaylistId);
    }

    [Fact]
    public async Task AnAutoplayItemSendsTheTrackItWasRecommendedFrom()
    {
        var playing = Make.Track("Playing");
        var next = Make.Track("Recommended");
        _api.RecommendationsForTrack(playing.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([next]));
        _player.Autoplay = true;
        _player.Play([playing], _ => null);
        Loaded();
        for (var n = 0; n < 200 && _player.Queue.Count < 2; n++) await Task.Delay(10);
        Assert.Equal(next.Id, _player.Queue[1].Track.Id);

        _player.Handle(new EngineEvent.PlaylistPos(1));

        Assert.Equal(next.Id, Logs[^1].TrackId);
        Assert.Equal(playing.Id, Logs[^1].SeedTrackId);
    }

    [Fact]
    public async Task ARadioSendsItsSeedTrackForEveryTrackAfterTheFirst()
    {
        var seed = Make.Track("Seed");
        var similar = Make.Track("Similar");
        _api.RadioForTrack(seed.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([seed, similar]));

        await _shell.StartRadio(seed);
        Loaded();
        _player.Handle(new EngineEvent.PlaylistPos(1));

        Assert.Equal([seed.Id, similar.Id], Logs.Select(l => l.TrackId));
        Assert.Null(Logs[0].SeedTrackId);
        Assert.Equal(seed.Id, Logs[1].SeedTrackId);
        Assert.All(Logs, l => Assert.Null(l.SeedPlaylistId));
    }

    [Fact]
    public async Task APlaylistSuggestionSendsThePlaylist()
    {
        var id = Guid.NewGuid();
        var inPlaylist = Make.Track("In");
        var suggestion = Make.Track("Suggested");
        _api.Playlist(id, Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = id, Name = "Late night rollers", Description = "", TrackCount = 1, DurationInSeconds = inPlaylist.DurationInSeconds,
            Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = [new PlaylistTrackDto { Id = Guid.NewGuid(), Position = 0, AddedAt = DateTimeOffset.UnixEpoch, Track = inPlaylist }],
        });
        _api.RecommendationsForPlaylist(id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([suggestion]));
        var page = new PlaylistPageViewModel(_shell, id, "Late night rollers");
        await page.EnsureLoaded();
        await page.Extras;

        page.MoreLikeThis[0].Row.PlayCommand.Execute(null);
        Loaded();

        var log = Assert.Single(Logs);
        Assert.Equal(suggestion.Id, log.TrackId);
        Assert.Equal(id, log.SeedPlaylistId);
        Assert.Null(log.SeedTrackId);
        Assert.Null(log.PlaylistId);
    }

    [Fact]
    public void ARequestNeverHasTwoSeedsOrTheTrackAsItsOwnSeed()
    {
        var track = Make.Track("One");
        var seed = Guid.NewGuid();
        var playlist = Guid.NewGuid();
        var id = Guid.NewGuid();

        var both = PlayReporter.Request(new QueueItem(track, null, Seed: seed, SeedPlaylist: playlist), id);
        Assert.Equal(seed, both.SeedTrackId);
        Assert.Null(both.SeedPlaylistId);

        var own = PlayReporter.Request(new QueueItem(track, null, Seed: track.Id, SeedPlaylist: playlist), id);
        Assert.Null(own.SeedTrackId);
        Assert.Equal(playlist, own.SeedPlaylistId);

        var from = PlayReporter.Request(new QueueItem(track, null, Playlist: playlist), id);
        Assert.Equal(new LogPlayRequest { Id = id, TrackId = track.Id, PlaylistId = playlist }, from);
    }
}
