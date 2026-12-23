using Avalonia.Headless.XUnit;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Task 466: Tracks in the sidebar, a Tracks page the server pages, Shuffle with a new order and no long or hidden
/// tracks, and a queue that holds 500 ahead (so Play on takes them along).
/// </summary>
[Collection(nameof(Snapshots))]
public class TracksPageTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-tracks-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeFiles _files = new();
    private readonly ICoralApi _api = Make.Api();
    private readonly DownloadStore _store;
    private readonly Player _player;
    private readonly ShellViewModel _shell;

    /// <summary>1,200 tracks, and a 1-hour mix on "Salt Marsh".</summary>
    private readonly List<SimpleTrackDto> _library;
    private readonly SimpleTrackDto _mix;

    public TracksPageTests()
    {
        _store = new DownloadStore(() => _api, Path.Combine(_root, "music"), Path.Combine(_root, "index"), _files);
        _player = new Player(new FakeEngine(), () => _api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(_root, "session")), null,
            new PreferencesStore(Path.Combine(_root, "prefs")), _store) { Api = _api };
        DownloadStore.Current = _store;
        _library = Enumerable.Range(0, 1200).Select(i => Make.Track($"Tune {i:D4}", artist: i % 10 == 0 ? "Salt Marsh" : "Tidal Lines")).ToList();
        _mix = Make.Track("Long mix", artist: "Salt Marsh", seconds: 3600);
        _library.Add(_mix);
        Make.ServeTracks(_api, _library);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private IReadOnlyList<SimpleTrackDto> Listed(string find = "") => _library
        .Where(t => find.Length == 0 || t.Title.Contains(find, StringComparison.OrdinalIgnoreCase) || t.ArtistLine().Contains(find, StringComparison.OrdinalIgnoreCase))
        .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private async Task<TracksPageViewModel> Open()
    {
        var page = new TracksPageViewModel(_shell);
        await page.EnsureLoaded();
        return page;
    }

    private List<Guid> QueueIds() => _player.Queue.Select(q => q.Track.Id).ToList();

    [AvaloniaFact]
    public void TheSidebarRowLightsOnTracks()
    {
        Assert.Equal(NavSection.Tracks, new TracksPageViewModel(_shell).Section);
    }

    [AvaloniaFact]
    public async Task ThePageHasARowPerTrackAndLoadsAPageWhenItsRowsShow()
    {
        var page = await Open();

        Assert.Equal(_library.Count, page.Tracks.Count);
        Assert.Equal("1,201 tracks", page.CountLine);
        Assert.Equal(Listed()[0].Id, page.Tracks[0].Track.Id);
        Assert.Equal(Guid.Empty, page.Tracks[450].Track.Id);
        _ = _api.Received(1).TrackPage(TrackSort.Title, "", 0, 200, Arg.Any<CancellationToken>());

        page.Shown(450);
        await Until(() => page.Tracks[450].Track.Id != Guid.Empty);
        Assert.Equal(Listed()[450].Id, page.Tracks[450].Track.Id);
        Assert.Equal(Listed()[400].Id, page.Tracks[400].Track.Id);
        Assert.Equal(Guid.Empty, page.Tracks[399].Track.Id);
    }

    [AvaloniaFact]
    public async Task ShufflePlaysAtOnceHolds500AheadAndTopsUp()
    {
        var page = await Open();
        _player.Shuffle = true;

        await page.ShufflePlayCommand.ExecuteAsync(null);
        await Until(() => _player.Queue.Count == 501);

        var first = QueueIds();
        Assert.False(_player.Shuffle);
        Assert.Equal(501, first.Distinct().Count());
        Assert.DoesNotContain(_mix.Id, first);
        Assert.NotEqual(Listed().Take(501).Select(t => t.Id), first);

        // 60 on: fewer than 450 ahead, so it fills back to 500.
        _player.Jump(60);
        await Until(() => _player.Queue.Count == 561);
        Assert.Equal(first, QueueIds().Take(501));
        Assert.Equal(561, QueueIds().Distinct().Count());

        // Another Shuffle: another order.
        await page.ShufflePlayCommand.ExecuteAsync(null);
        await Until(() => _player.Queue.Count == 501);
        Assert.NotEqual(first, QueueIds());
    }

    [AvaloniaFact]
    public async Task ShuffleWithFindPlaysExactlyTheTracksShownTheLongOneToo()
    {
        var page = await Open();
        page.Find = "salt";
        await Until(() => page.Tracks.Count == Listed("salt").Count);

        await page.ShufflePlayCommand.ExecuteAsync(null);
        await Until(() => _player.Queue.Count == Listed("salt").Count);

        Assert.Equal(Listed("salt").Select(t => t.Id).Order(), QueueIds().Order());
        Assert.Contains(_mix.Id, QueueIds());
    }

    [AvaloniaFact]
    public async Task ARowPlaysOnThroughTheWholeListPastTheLoadedRows()
    {
        var page = await Open();

        page.Tracks[2].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 501);

        Assert.Equal(Listed().Skip(2).Take(501).Select(t => t.Id), QueueIds());
        Assert.Equal(PlaybackContextKind.Tracks, _player.Context?.Kind);
    }

    [AvaloniaFact]
    public async Task AnotherPlayStopsTheTopUp()
    {
        var page = await Open();
        page.Tracks[0].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 501);

        _shell.Play([Make.Track("Elsewhere")], 0, null);
        Assert.Single(_player.Queue);
        await Task.Delay(100);
        Assert.Single(_player.Queue);
    }

    [AvaloniaFact]
    public async Task AnAlbumStartedWhileTheNextPageLoadsKeepsItsOwnQueue()
    {
        var page = await Open();
        var held = new TaskCompletionSource<TrackPageDto>();
        var list = Listed();
        _api.TrackPage(Arg.Any<TrackSort>(), Arg.Any<string>(), Arg.Is<int>(o => o > 0), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => held.Task);

        page.Tracks[0].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 50);
        _ = _api.Received().TrackPage(Arg.Any<TrackSort>(), Arg.Any<string>(), 50, Arg.Any<int>(), Arg.Any<CancellationToken>());
        var album = new[] { Make.Track("Album 1"), Make.Track("Album 2"), Make.Track("Album 3") };
        _shell.Play(album, 0, new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        held.SetResult(new TrackPageDto { Total = list.Count, Tracks = list.Skip(50).Take(200).ToList() });
        await Task.Delay(100);

        Assert.Equal(album.Select(t => t.Id), QueueIds());
    }

    [AvaloniaFact]
    public async Task AnAlbumStartedWhileShuffleStartsWins()
    {
        var page = await Open();
        var held = new TaskCompletionSource<ShuffleDto>();
        _api.Shuffle(Arg.Any<Guid?>(), Arg.Any<Guid?>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(held.Task);

        var shuffle = page.ShufflePlayCommand.ExecuteAsync(null);
        var album = new[] { Make.Track("Album 1"), Make.Track("Album 2") };
        _shell.Play(album, 0, new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        held.SetResult(new ShuffleDto { Seed = Guid.NewGuid(), Tracks = Listed().Take(50).ToList() });
        await shuffle;

        Assert.Equal(album.Select(t => t.Id), QueueIds());
    }

    [AvaloniaFact]
    public async Task WithShuffleOnARowPlaysFirstThenTheWholeListInRandomOrder()
    {
        var page = await Open();
        _player.Shuffle = true;

        page.Tracks[2].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 501);

        var ids = QueueIds();
        var clicked = Listed()[2].Id;
        Assert.Equal(clicked, ids[0]);
        Assert.Equal(501, ids.Distinct().Count());
        // Past the first 50 too: not the list's order.
        // Their places in the list go up and down (in list order they would only go up).
        var listed = Listed();
        var place = Enumerable.Range(0, listed.Count).ToDictionary(i => listed[i].Id);
        var later = ids.Skip(51).Take(200).Select(id => place[id]).ToList();
        Assert.True(later.Skip(1).Where((p, i) => p < later[i]).Count() > 50);
        Assert.True(_player.Shuffle);
    }

    /// <summary>
    /// Controlling another device: the next 450 go there as Add to queue, also while this computer still shows the old
    /// context (the hub mirrors the Tracks context back later).
    /// </summary>
    [AvaloniaFact]
    public async Task ShuffleOnAnotherDeviceSendsIt500EvenBeforeTheContextComesBack()
    {
        var page = await Open();
        var sent = new List<PlaybackCommandDto>();
        _player.Context = new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid());
        _player.Remote = sent.Add;

        await page.ShufflePlayCommand.ExecuteAsync(null);
        await Until(() => sent.Where(c => c.Kind == PlaybackCommandKind.AddToQueue).Sum(c => c.TrackIds!.Count) == 450);

        var first = sent.Single(c => c.Kind == PlaybackCommandKind.PlayTracks).TrackIds!;
        var added = sent.Where(c => c.Kind == PlaybackCommandKind.AddToQueue).SelectMany(c => c.TrackIds!).ToList();
        Assert.Equal(50, first.Count);
        Assert.Equal(500, first.Concat(added).Distinct().Count());
    }

    [AvaloniaFact]
    public async Task AnotherPlayThereStopsTheFillForTheOtherDevice()
    {
        var page = await Open();
        var sent = new List<PlaybackCommandDto>();
        _player.Remote = c =>
        {
            sent.Add(c);
            // The hub mirrors the Tracks context back, then the other device plays an album.
            if (c.Kind == PlaybackCommandKind.PlayTracks) _player.Context = new PlaybackContext(PlaybackContextKind.Tracks, Guid.Empty);
            if (c.Kind == PlaybackCommandKind.AddToQueue) _player.Context = new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid());
        };

        await page.ShufflePlayCommand.ExecuteAsync(null);
        await Until(() => sent.Any(c => c.Kind == PlaybackCommandKind.AddToQueue));
        await Task.Delay(200);

        Assert.Single(sent, c => c.Kind == PlaybackCommandKind.AddToQueue);
    }

    [AvaloniaFact]
    public async Task OfflineShuffleLeavesOutLongAndHiddenDownloadsWithFindItPlaysWhatIsShown()
    {
        var keep = Make.Track("Keep", artist: "Salt Marsh");
        var hidden = Make.Track("Hidden", artist: "Salt Marsh");
        var mix = Make.Track("Mix", artist: "Salt Marsh", seconds: 3600);
        foreach (var t in new[] { keep, hidden, mix }) await Download(t);
        _api.ExcludedTracks(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ExcludedTrackDto>>(
            [new ExcludedTrackDto { Track = hidden, ExcludedAt = DateTimeOffset.Now }]));
        _shell.Offline = true;
        var page = await Open();
        Assert.Equal(3, page.Tracks.Count);

        await page.ShufflePlayCommand.ExecuteAsync(null);
        Assert.Equal([keep.Id], QueueIds());

        page.Find = "salt";
        await Until(() => page.Tracks.Count == 3);
        await page.ShufflePlayCommand.ExecuteAsync(null);
        Assert.Equal(new[] { keep.Id, hidden.Id, mix.Id }.Order(), QueueIds().Order());
    }

    private async Task Download(SimpleTrackDto t)
    {
        _api.Sync(DownloadScope.Track, t.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Track, ScopeId = t.Id,
            Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
            Tracks =
            [
                new DownloadTrackDto
                {
                    Track = new TrackDto
                    {
                        Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists,
                        Genres = [], Favorited = false, Format = t.Format,
                        Album = new SimpleAlbumDto { Id = t.Album.Id, Name = t.Album.Name, Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false },
                    },
                    SearchText = t.Title, Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = 4,
                    Link = $"http://127.0.0.1:5036/api/downloads/file/{t.Id}",
                },
            ],
        }));
        _store.Download(new DownloadItem(DownloadScope.Track, t.Id, t.Title, "Track", [], "original", null, [new DownloadEntry(t)], DateTimeOffset.Now));
        await Until(() => _store.Local(t.Id) is not null);
    }
}
