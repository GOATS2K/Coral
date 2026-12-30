using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Task 466: Tracks in the sidebar, a Tracks page the server pages, Shuffle with a new order and no long or hidden
/// tracks, and a queue of at most 500 tracks from one request.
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
    public async Task ShufflePlays500RandomTracksWithNoLongOnesInAnotherOrderEachTime()
    {
        var page = await Open();
        _player.Shuffle = true;

        await page.ShufflePlayCommand.ExecuteAsync(null);

        var first = QueueIds();
        Assert.Equal(500, first.Distinct().Count());
        Assert.DoesNotContain(_mix.Id, first);
        Assert.False(_player.Shuffle);
        await page.ShufflePlayCommand.ExecuteAsync(null);
        Assert.NotEqual(first, QueueIds());
    }

    [AvaloniaFact]
    public async Task ShuffleWithFindPlaysExactlyTheTracksShownTheLongOneToo()
    {
        var page = await Open();
        page.Find = "salt";
        await Until(() => page.Tracks.Count == Listed("salt").Count);

        await page.ShufflePlayCommand.ExecuteAsync(null);

        Assert.Equal(Listed("salt").Select(t => t.Id).Order(), QueueIds().Order());
        Assert.Contains(_mix.Id, QueueIds());
    }

    [AvaloniaFact]
    public async Task ARowPlaysTheNext500OfTheListPastTheLoadedRowsWith100BeforeItForPrevious()
    {
        var page = await Open();

        page.Tracks[150].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 600);

        Assert.Equal(Listed().Skip(50).Take(600).Select(t => t.Id), QueueIds());
        Assert.Equal(100, _player.Index);
        Assert.Equal(PlaybackContextKind.Tracks, _player.Context?.Kind);
    }

    [AvaloniaFact]
    public async Task PlayStartsAtTheFirstRow()
    {
        var page = await Open();

        page.PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 500);

        Assert.Equal(Listed().Take(500).Select(t => t.Id), QueueIds());
        Assert.Equal(0, _player.Index);
    }

    [AvaloniaFact]
    public async Task WithShuffleOnARowPlaysFirstThenIts500InRandomOrder()
    {
        var page = await Open();
        _player.Shuffle = true;

        page.Tracks[2].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 502);

        var from = Listed().Take(502).Select(t => t.Id).ToList();
        Assert.Equal(from[2], QueueIds()[0]);
        Assert.Equal(from.Order(), QueueIds().Order());
        Assert.NotEqual(from, QueueIds());
    }

    [AvaloniaFact]
    public async Task AnAlbumStartedWhileShuffleLoadsWins()
    {
        var page = await Open();
        var held = new TaskCompletionSource<IReadOnlyList<SimpleTrackDto>>();
        _api.Shuffle(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(held.Task);

        var shuffle = page.ShufflePlayCommand.ExecuteAsync(null);
        var album = new[] { Make.Track("Album 1"), Make.Track("Album 2") };
        _shell.Play(album, 0, new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        held.SetResult(Listed().Take(500).ToList());
        await shuffle;

        Assert.Equal(album.Select(t => t.Id), QueueIds());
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
        await _store.Download(new DownloadItem(DownloadScope.Track, t.Id, t.Title, "Track", [], "original", null, [new DownloadEntry(t)], DateTimeOffset.Now));
        await Until(() => _store.Local(t.Id) is not null);
    }

    // MARK: Picking rows not loaded yet

    [AvaloniaFact]
    public async Task AShiftRangeOverRowsNotLoaded_CountsThem_AndTheirIdsComeFromTheServer()
    {
        var page = await Open();
        _shell.CurrentPage = page;
        _shell.IsAdmin = true;
        var rows = page.Tracks;
        Assert.Equal(Guid.Empty, rows[450].Track.Id);

        Assert.True(_shell.PickClick(rows[0], rows, ShellViewModel.PickModifier));
        // Ctrl/⌘ on a row not loaded takes nothing
        Assert.True(_shell.PickClick(rows[700], rows, ShellViewModel.PickModifier));
        Assert.False(rows[700].Picked);
        Assert.True(_shell.PickClick(rows[450], rows, Avalonia.Input.KeyModifiers.Shift));

        var menu = _shell.MenuFor(rows[0])!;
        Assert.Equal("451 tracks", menu[0].Label);

        var ids = await page.PickedTracks(Enumerable.Range(0, 451).ToList(), null);
        Assert.Equal(Listed().Take(451).Select(t => t.Id), ids.Select(t => t.Id));
        await _api.Received().TrackIds(TrackSort.Title, "", 200, 251, Arg.Any<CancellationToken>());

        // For the queue, the first 500 as whole tracks
        var queued = await page.PickedTracks(Enumerable.Range(0, 451).ToList(), ShellViewModel.MaxQueued);
        Assert.Equal(Listed().Take(451).Select(t => t.Title), queued.Select(t => t.Title));
    }

    [AvaloniaFact]
    public async Task APickedRowNotLoaded_StaysPickedWhenItsPageLoads()
    {
        var page = await Open();
        _shell.CurrentPage = page;
        var rows = page.Tracks;
        _shell.PickClick(rows[0], rows, ShellViewModel.PickModifier);
        _shell.PickClick(rows[250], rows, Avalonia.Input.KeyModifiers.Shift);

        page.Shown(250);
        await Until(() => rows[250].Track.Id != Guid.Empty);

        Assert.True(rows[250].Picked);
        Assert.Equal(251, _shell.PickedRows.Count);
    }

    [AvaloniaFact]
    public async Task AnotherSortOrFind_ClearsThePick()
    {
        var page = await Open();
        _shell.CurrentPage = page;
        var rows = page.Tracks;
        _shell.PickClick(rows[0], rows, ShellViewModel.PickModifier);
        _shell.PickClick(rows[3], rows, Avalonia.Input.KeyModifiers.Shift);

        page.Find = "Tune 00";
        await Until(() => _shell.PickedRows.Count == 0);
    }

    /// <summary>The API of a server with Recently modified: the library backwards is its order by date.</summary>
    private List<SimpleTrackDto> ServeModified()
    {
        var byDate = _library.AsEnumerable().Reverse().ToList();
        _api.TrackPage(TrackSort.Modified, "", Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => new TrackPageDto { Total = byDate.Count, Tracks = byDate.Skip(ci.ArgAt<int>(2)).Take(ci.ArgAt<int>(3)).ToList() });
        ServeAlbum(DateTimeOffset.UnixEpoch);
        return byDate;
    }

    private void ServeAlbum(DateTimeOffset? modified)
    {
        IReadOnlyList<SimpleAlbumDto> albums =
            [new() { Id = Guid.NewGuid(), Name = "Low Tide", ReleaseYear = 2020, Artists = [], CreatedAt = DateTimeOffset.UnixEpoch, ModifiedAt = modified, Favorited = false }];
        _api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(albums);
        _api.AllAlbums(Arg.Any<CancellationToken>()).Returns(albums);
    }

    [AvaloniaFact]
    public async Task RecentlyModifiedPlaysInItsOrderAndIsRemembered()
    {
        var byDate = ServeModified();
        var page = await Open();
        await page.Extras;
        Assert.Equal("Title", page.CurrentSort);

        page.SortChoices.Single(c => c.Label == "Recently modified").PickCommand.Execute(null);
        await Until(() => page.Tracks[0].Track.Id == byDate[0].Id);
        page.Tracks[150].PlayCommand.Execute(null);
        await Until(() => _player.Queue.Count == 600);

        Assert.Equal(byDate.Skip(50).Take(600).Select(t => t.Id), QueueIds());
        var again = await Open();
        Assert.Equal("Recently modified", again.CurrentSort);
        Assert.Equal(byDate[0].Id, again.Tracks[0].Track.Id);
    }

    [AvaloniaFact]
    public async Task AServerFromBeforeRecentlyModified_HasNoSuchChoice_AndARememberedOneWaitsForItsUpdate()
    {
        ServeAlbum(modified: null);
        _api.TrackPage(TrackSort.Modified, Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<TrackPageDto>(_ => throw new CoralApiException(new ApiError { Error = "sort: The value 'Modified' is not valid." }, System.Net.HttpStatusCode.BadRequest));
        _shell.SavePrefs(_shell.Prefs with
        {
            Sorts = new Dictionary<string, string> { [nameof(TracksPageViewModel)] = "Recently modified", [nameof(AlbumsPageViewModel)] = "Recently modified" },
        });

        var page = await Open();
        await page.Extras;
        Assert.Null(page.Error);
        Assert.Equal(Listed()[0].Id, page.Tracks[0].Track.Id);
        Assert.Equal("Title", page.SortChoices.Single(c => c.IsSelected).Label);
        Assert.DoesNotContain("Recently modified", page.SortOrders);
        var albums = new AlbumsPageViewModel(_shell);
        await albums.EnsureLoaded();
        Assert.Equal("Recently added", albums.CurrentSort);
        Assert.DoesNotContain("Recently modified", albums.SortOrders);

        var byDate = ServeModified();
        var updated = await Open();
        await Until(() => updated.Tracks[0].Track.Id == byDate[0].Id);
        Assert.Equal("Recently modified", updated.CurrentSort);
    }

    /// <summary>The DJ's way: one tune, what mixes with it, one key less, and all tracks again, with real clicks.</summary>
    [AvaloniaFact]
    public async Task StartFromATrackShowsPlaysAndShufflesWhatMixesWithIt()
    {
        static SimpleTrackDto InKey(string title, string key) => Make.Track(title) with
        {
            Key = new TrackKeyDto { Camelot = key, Name = MusicalKey.Traditional(key), Source = MusicalKeySource.Tag }, Bpm = 172,
        };
        List<SimpleTrackDto> library = [InKey("Blue Shadow", "5A"), InKey("Bottles", "5A"), InKey("Foundations", "4A"), InKey("Relapse", "5B"), InKey("Far Away", "9A")];
        var api = Make.Api();
        Make.ServeTracks(api, library);
        var ui = await ViewShell.Create(api, name: "tracks-mix");
        var window = ui.Window();
        async Task Click(Func<Button, bool> which)
        {
            Button? button = null;
            await Until(() =>
            {
                window.CaptureRenderedFrame();
                button = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && which(b));
                return button is not null;
            });
            var at = button!.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
        }
        Task ClickNamed(string name) => Click(b => b.Content as string == name || AutomationProperties.GetName(b) == name);
        string[] Queue() => ui.Player.Queue.Select(q => q.Track.Title).Order().ToArray();
        try
        {
            ui.Shell.GoTracksCommand.Execute(null);
            var page = Assert.IsType<TracksPageViewModel>(ui.Shell.CurrentPage);

            await ClickNamed("Start from a track");
            window.CaptureRenderedFrame();
            window.KeyTextInput("blue");
            await Until(() => page.Filter.Starts.Count == 1);
            await Click(b => b.DataContext is MixStart);

            await Until(() => page.CountLine == "3 tracks");
            Assert.Equal("Sort by: Most alike", page.SortChip);
            Assert.True(ui.Shell.TrackInfo.KeyShown);
            _ = api.Received().TrackPage(TrackSort.Alike, "", 0, 200, Arg.Any<CancellationToken>(),
                Arg.Is<TrackMix?>(m => m!.Seed!.Title == "Blue Shadow" && m.Keys.Order().SequenceEqual(new[] { "4A", "5A", "5B", "6A", "7A" }) && m.From == 165.1 && m.To == 178.9));

            await ClickNamed("5A");
            await Until(() => page.CountLine == "2 tracks");
            page.Tracks[0].PlayCommand.Execute(null);
            await Until(() => Queue().SequenceEqual(["Foundations", "Relapse"]));
            await ClickNamed("Shuffle");
            _ = api.Received().Shuffle("", 500, Arg.Any<CancellationToken>(), Arg.Is<TrackMix?>(m => m!.Keys.Count == 4));

            await ClickNamed("Show all tracks");
            await Until(() => page.CountLine == "5 tracks");
            Assert.Equal("Sort by: Title", page.SortChip);
            Assert.False(ui.Shell.TrackInfo.KeyShown);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>The server drops as the user picks "Show all tracks": the downloaded tracks show, and all tracks once it is back.</summary>
    [AvaloniaFact]
    public async Task AFilterClearedAsTheServerDropsLoadsAllTracksOnceItIsBack()
    {
        _shell.Navigate(new TracksPageViewModel(_shell));
        var page = (TracksPageViewModel)_shell.CurrentPage!;
        await Until(() => page.CanFilter);
        page.Filter.Show(TrackMix.None with { Keys = ["8A"] });
        await Until(() => page.CountLine == "0 tracks" && page.NoMatches);

        var down = true;
        _api.TrackPage(TrackSort.Title, "", 0, 200, Arg.Any<CancellationToken>(), null).Returns(_ => down
            ? throw CoralApiException.UnreachableServer(new HttpRequestException("down"))
            : Task.FromResult(new TrackPageDto { Total = _library.Count, Tracks = Listed().Take(200).ToList() }));
        page.Filter.ClearCommand.Execute(null);
        await Until(() => _shell.Offline);
        Assert.False(page.NoMatches);

        down = false;
        await _shell.RetryOfflineCommand.ExecuteAsync(null);
        await Until(() => page.CountLine == "1,201 tracks" && page.Tracks.Count == _library.Count);
    }
}
