using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// Task 471: a filter on Search lists every match, 200 at a time as it scrolls, with its count and its place kept. Play
/// goes on past the loaded rows. Offline and Downloaded only play and count what is on this computer.
/// </summary>
[Collection(nameof(Snapshots))]
public class SearchPagingTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-search-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeFiles _files = new();
    private readonly ICoralApi _api = Make.Api();
    private readonly DownloadStore _store;
    private readonly List<TrackDto> _tracks = Enumerable.Range(0, 1200).Select(i => Full($"Reef {i:D4}")).ToList();
    private readonly List<SimpleAlbumDto> _albums = Enumerable.Range(0, 450).Select(i => Album($"Reef Album {i:D3}")).ToList();
    private readonly List<SimpleArtistDto> _artists = Enumerable.Range(0, 450).Select(i => new SimpleArtistDto { Id = Guid.NewGuid(), Name = $"Reef Artist {i:D3}", Favorited = false }).ToList();

    public SearchPagingTests()
    {
        Motion.Override = true;
        _store = new DownloadStore(() => _api, Path.Combine(_root, "music"), Path.Combine(_root, "index"), _files);
        _api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(Answer(ci.ArgAt<string>(0), ci.ArgAt<SearchType>(1), 0, ci.ArgAt<int>(2))));
        _api.SearchPage(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(Answer(ci.ArgAt<string>(0), ci.ArgAt<SearchType>(1), ci.ArgAt<int>(2), ci.ArgAt<int>(3))));
    }

    public void Dispose()
    {
        Motion.Override = null;
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>As the server answers: a type's list alone is paged, All has the first of each.</summary>
    private SearchResult Answer(string q, SearchType type, int offset, int limit)
    {
        bool Has(string name) => name.Contains(q, StringComparison.OrdinalIgnoreCase);
        var tracks = _tracks.Where(t => Has(t.Title)).ToList();
        var albums = _albums.Where(a => Has(a.Name)).ToList();
        var artists = _artists.Where(a => Has(a.Name)).ToList();
        List<T> Page<T>(List<T> list, SearchType of) => type == of || type == SearchType.All ? list.Skip(offset).Take(limit).ToList() : [];
        return new SearchResult
        {
            Tracks = Page(tracks, SearchType.Tracks), Albums = Page(albums, SearchType.Albums), Artists = Page(artists, SearchType.Artists),
            TotalTracks = tracks.Count, TotalAlbums = albums.Count, TotalArtists = artists.Count,
        };
    }

    private static SimpleAlbumDto Album(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false };

    private static TrackDto Full(string title, string artist = "Tidal Lines") => new()
    {
        Id = Guid.NewGuid(), Title = title, DurationInSeconds = 200, TrackNumber = 1, DiscNumber = 1, Album = Album("Low Tide"),
        Artists = [new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = artist, Favorited = false, Role = ArtistRole.Main }],
        Genres = [], Favorited = false, Format = new AudioFormatDto { SampleRate = 44100, Bitrate = 1000 },
    };

    private static Task Until(Func<bool> done) => ServerModeViewTests.Pump(done, TimeSpan.FromSeconds(10));
    private static async Task Reached(Func<bool> done)
    {
        await Until(done);
        Assert.True(done());
    }

    private async Task<ViewShell> Shell() => await ViewShell.Create(_api, name: "search-pages", downloads: _store);

    private static async Task<SearchPageViewModel> Open(ViewShell ui, SearchFilter filter, string text = "reef")
    {
        ui.Shell.SearchText = text;
        var page = Assert.IsType<SearchPageViewModel>(ui.Shell.CurrentPage);
        page.SetFilterCommand.Execute(filter);
        await Reached(() => page.CountLine.Length > 0 || page.ShowTopRow || page.NoResults is not null || page.FilteredOut is not null);
        return page;
    }

    private static List<Guid> Queue(ViewShell ui) => ui.Player.Queue.Select(q => q.Track.Id).ToList();
    private static ScrollViewer Scroller(Window w) => w.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");

    [AvaloniaFact]
    public async Task AFilterHasARowForEveryMatchAndLoadsAPageWhenItsRowsShow()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);

        Assert.Equal("1,200 tracks", page.CountLine);
        Assert.Equal(1200, page.MatchRows.Count);
        Assert.Equal(_tracks[199].Id, page.MatchRows[199].Track.Id);
        Assert.Equal(Guid.Empty, page.MatchRows[450].Track.Id);
        _ = _api.DidNotReceiveWithAnyArgs().SearchPage(default!, default, default, default);

        page.Shown(450);
        page.Shown(451);
        await Reached(() => page.MatchRows[450].Track.Id == _tracks[450].Id);
        Assert.Equal(Guid.Empty, page.MatchRows[399].Track.Id);
        _ = _api.Received(1).SearchPage("reef", SearchType.Tracks, 400, 200, Arg.Any<CancellationToken>());
    }

    [AvaloniaTheory]
    [InlineData(SearchFilter.Albums, "450 albums", "Reef Album 449")]
    [InlineData(SearchFilter.Artists, "450 artists", "Reef Artist 449")]
    public async Task CardsGoOnToTheLastMatchAndBackReturnsToTheirPlace(SearchFilter filter, string count, string last)
    {
        var ui = await Shell();
        var window = ui.Window();
        try
        {
            var page = await Open(ui, filter);
            Assert.Equal(count, page.CountLine);
            var scroller = Scroller(window);
            await Until(() => scroller.Extent.Height > 5000);
            scroller.Offset = new Vector(0, scroller.Extent.Height);
            await Reached(() => page.MatchCards[^1].Title == last);
            var place = scroller.Offset.Y;
            Assert.True(place > 5000);

            ui.Shell.GoPlaylistsCommand.Execute(null);
            await Until(() => scroller.Offset.Y == 0);
            Assert.Equal(0, scroller.Offset.Y);
            Assert.Equal("", ui.Shell.SearchText);

            ui.Shell.GoBackCommand.Execute(null);
            await Reached(() => Math.Abs(scroller.Offset.Y - place) < 1);
            Assert.Equal("reef", ui.Shell.SearchText);
            Assert.Equal(filter, page.Filter);

            ui.Shell.SearchText = "reef a";
            await Reached(() => scroller.Offset.Y == 0);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task AllIsShortAndSeeAllShowsWhenTheRowHoldsLess()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.All);

        Assert.Equal("", page.CountLine);
        Assert.Equal(4, page.ShownTracks.Count());
        Assert.Equal(ui.Shell.CardColumns, page.ShownArtists.Count());
        Assert.True(page is { MoreTracks: true, MoreAlbums: true, MoreArtists: true, ShowArtists: true });

        // As many albums as the row holds: nothing more to see.
        _albums.RemoveRange(ui.Shell.CardColumns, _albums.Count - ui.Shell.CardColumns);
        ui.Shell.SearchText = "ree";
        await Reached(() => !page.MoreAlbums && page.ShowAlbums);
        Assert.True(page.MoreArtists);
    }

    [AvaloniaFact]
    public async Task AnAnswerForOldTextNeverGetsIntoTheNewList()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);
        var held = new TaskCompletionSource<SearchResult>();
        _api.SearchPage("reef", SearchType.Tracks, 200, 200, Arg.Any<CancellationToken>()).Returns(held.Task);
        page.Shown(250);

        ui.Shell.SearchText = "reef 0";
        await Reached(() => page.CountLine == "1,000 tracks");
        held.SetResult(Answer("1", SearchType.Tracks, 0, 200));
        await ServerModeViewTests.Pump(() => page.MatchRows[200].Track.Id != Guid.Empty, TimeSpan.FromMilliseconds(500));
        Assert.Equal(Guid.Empty, page.MatchRows[200].Track.Id);
    }

    [AvaloniaTheory]
    [InlineData(SearchFilter.Tracks, SearchType.Tracks)]
    [InlineData(SearchFilter.Albums, SearchType.Albums)]
    public async Task AFiltersLateAnswerNeverShowsUnderAll(SearchFilter filter, SearchType type)
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.All);
        var held = new TaskCompletionSource<SearchResult>();
        _api.Search("reef", type, 200, Arg.Any<CancellationToken>()).Returns(held.Task);

        page.SetFilterCommand.Execute(filter);
        page.SetFilterCommand.Execute(SearchFilter.All);
        held.SetResult(Answer("reef", type, 0, 200));
        await ServerModeViewTests.Pump(() => page.MatchRows.Count + page.MatchCards.Count > 0, TimeSpan.FromMilliseconds(500));

        Assert.Empty(page.MatchRows);
        Assert.Empty(page.MatchCards);
        Assert.True(page is { ShowTracks: true, ShowAlbums: true, ShowArtists: true });
    }

    [AvaloniaFact]
    public async Task BackAtAnotherWidthShowsEveryCardAndLoadsTheRest()
    {
        var ui = await Shell();
        var window = ui.Window(1440);
        try
        {
            var page = await Open(ui, SearchFilter.Albums);
            var wide = ui.Shell.CardColumns;
            ui.Shell.GoPlaylistsCommand.Execute(null);
            window.Width = 1024;
            await Reached(() => ui.Shell.CardColumns < wide);

            ui.Shell.GoBackCommand.Execute(null);
            var scroller = Scroller(window);
            await Reached(() => scroller.Extent.Height > 450 / ui.Shell.CardColumns * 150);
            for (var y = 0d; y < scroller.Extent.Height; y += 600)
            {
                scroller.Offset = new Vector(0, y);
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(30));
            }
            await Reached(() => page.MatchCards.All(c => c.Title.Length > 0));
            Assert.Equal(_albums.Select(a => a.Name), page.MatchCards.Select(c => c.Title));
        }
        finally { window.Close(); }
    }

    /// <summary>The server's later pages wait until the test lets them go.</summary>
    private TaskCompletionSource HoldPages()
    {
        var go = new TaskCompletionSource();
        _api.SearchPage(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(async ci =>
        {
            var answer = Answer(ci.ArgAt<string>(0), ci.ArgAt<SearchType>(1), ci.ArgAt<int>(2), ci.ArgAt<int>(3));
            await go.Task;
            return answer;
        });
        return go;
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATrackStartsAtOnceAndTheRestJoinsWithoutARestart(bool shuffle)
    {
        var engine = new FakeEngine();
        var ui = await ViewShell.Create(_api, engine, name: "search-pages", downloads: _store);
        var page = await Open(ui, SearchFilter.Tracks);
        ui.Player.Shuffle = shuffle;
        // Loaded: 0 to 199 and 400 to 599. The clicked one has 50 loaded before it.
        page.Shown(450);
        await Reached(() => page.MatchRows[450].Track.Id != Guid.Empty);
        var go = HoldPages();

        page.MatchRows[450].PlayCommand.Execute(null);
        Assert.Equal(_tracks[450].Id, ui.Player.Current?.Track.Id);
        Assert.Equal(200, ui.Player.Queue.Count);
        var entry = ui.Player.Current!.Id;
        await Until(() => engine.Calls.Any(c => c.StartsWith("replace")));
        ui.Player.SetPaused(true);
        go.SetResult();
        await Reached(() => ui.Player.Queue.Count == 600);

        Assert.Equal(entry, ui.Player.Current!.Id);
        Assert.Single(engine.Calls, c => c.StartsWith("replace"));
        var all = _tracks.Skip(350).Take(600).Select(t => t.Id).ToList();
        if (shuffle)
        {
            Assert.Equal(0, ui.Player.Index);
            Assert.Equal(all.Order(), Queue(ui).Order());
            Assert.NotEqual(all, Queue(ui));
            ui.Player.Shuffle = false;
            Assert.Equal(all.Count, Queue(ui).Count);
        }
        else
        {
            Assert.Equal(100, ui.Player.Index);
            Assert.Equal(all, Queue(ui));
        }
    }

    [AvaloniaTheory]
    [InlineData("album")]
    [InlineData("add")]
    [InlineData("clear")]
    public async Task WhatTheUserDoesMeanwhileDropsTheRest(string what)
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);
        var go = HoldPages();
        page.MatchRows[150].PlayCommand.Execute(null);
        var other = Make.Track("Another");
        if (what == "album") ui.Shell.Play([other], 0, new PlaybackContext(PlaybackContextKind.Album, Guid.NewGuid()));
        else if (what == "add") ui.Player.Enqueue(other, null);
        else ui.Player.ClearQueue();
        var queue = Queue(ui);

        go.SetResult();
        await ServerModeViewTests.Pump(() => ui.Player.Queue.Count > 300, TimeSpan.FromMilliseconds(500));
        Assert.Equal(queue, Queue(ui));
    }

    [AvaloniaFact]
    public async Task AFailedRestLeavesTheTrackPlaying()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);
        _api.SearchPage(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "Broken" }, HttpStatusCode.InternalServerError));
        page.MatchRows[150].PlayCommand.Execute(null);
        await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(200));
        Assert.Equal(_tracks[150].Id, ui.Player.Current?.Track.Id);
        Assert.Equal(150, ui.Player.Queue.Count);
    }

    [AvaloniaFact]
    public async Task ATrackPlaysTheMatchesFromThereWith100BeforeIt()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);

        page.MatchRows[150].PlayCommand.Execute(null);
        await Reached(() => ui.Player.Queue.Count == 600);

        Assert.Equal(_tracks.Skip(50).Take(600).Select(t => t.Id), Queue(ui));
        Assert.Equal(100, ui.Player.Index);
        Assert.Equal(PlaybackContextKind.Search, ui.Player.Context?.Kind);
    }

    [AvaloniaFact]
    public async Task ATrackUnderAllPlaysOnPastTheOverview()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.All);

        page.Tracks[1].PlayCommand.Execute(null);
        await Reached(() => ui.Player.Queue.Count == 501);

        Assert.Equal(_tracks.Take(501).Select(t => t.Id), Queue(ui));
        Assert.Equal(1, ui.Player.Index);
    }

    [AvaloniaFact]
    public async Task ALibraryChangeLoadsThePagesOnScreenAgainInPlace()
    {
        var ui = await Shell();
        var window = ui.Window();
        try
        {
            var page = await Open(ui, SearchFilter.Tracks);
            var scroller = Scroller(window);
            await Until(() => scroller.Extent.Height > 5000);
            scroller.Offset = new Vector(0, 52 * 500);
            await Reached(() => page.MatchRows[500].Track.Id == _tracks[500].Id);
            var place = scroller.Offset.Y;
            _tracks[500] = _tracks[500] with { Title = "Reef renamed" };
            _tracks.RemoveAt(1199);
            _api.ClearReceivedCalls();

            await page.Refresh();

            await Reached(() => page.MatchRows[500].Title == "Reef renamed");
            Assert.Equal("1,199 tracks", page.CountLine);
            Assert.Equal(place, scroller.Offset.Y);
            // The first page and the one on screen; the others when they show.
            Assert.Single(_api.ReceivedCalls(), c => c.GetMethodInfo().Name == nameof(ICoralApi.SearchPage));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task OfflineTheListIsTheLoadedRowsAndPlaysThemWithNoRequest()
    {
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);
        await Download(_tracks[10]);
        await Download(_tracks[450]);
        await Download(_tracks[900]);
        page.Shown(450);
        await Reached(() => page.MatchRows[450].Track.Id != Guid.Empty);

        ui.Shell.Offline = true;
        Assert.Equal("400 tracks", page.CountLine);
        Assert.True(page.ShowSaved);
        Assert.Equal(_tracks[400].Id, page.MatchRows[200].Track.Id);

        _api.ClearReceivedCalls();
        page.MatchRows[10].PlayCommand.Execute(null);
        // The downloaded ones of the list: 900 never loaded.
        Assert.Equal([_tracks[10].Id, _tracks[450].Id], Queue(ui));
        Assert.Equal(_tracks[10].Id, ui.Player.Current?.Track.Id);
        Assert.DoesNotContain(_api.ReceivedCalls(), c => c.GetMethodInfo().Name.StartsWith("Search"));

        ui.Shell.Offline = false;
        await Reached(() => page.CountLine == "1,200 tracks");
        Assert.False(page.ShowSaved);
    }

    [AvaloniaFact]
    public async Task OfflineAFilterWithNoSavedAnswerShowsWhatAllSaved()
    {
        var ui = await Shell();
        ui.Shell.Offline = true;
        _api.Search(Arg.Any<string>(), SearchType.Artists, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(CoralApiException.UnreachableServer(new HttpRequestException("Connection refused")));

        var page = await Open(ui, SearchFilter.Artists);

        Assert.Null(page.Error);
        Assert.Equal("24 artists", page.CountLine);
        Assert.True(page.ShowSaved);
    }

    [AvaloniaFact]
    public async Task DownloadedOnlyFindsEveryDownloadThatMatchesAndPlaysThatList()
    {
        // Past the server's first page, by its label's name; and one only the server's answer finds.
        var far = _tracks[900];
        var near = _tracks[3];
        await Download(far, "reef 0900 tidal lines low tide 2016 ambient reefer records ree001");
        await Download(near, "another text");
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.Tracks);
        page.DownloadedOnly = true;
        await Reached(() => page.CountLine == "2 tracks");
        Assert.Equal([near.Id, far.Id], page.MatchRows.Select(r => r.Track.Id));
        Assert.False(page.ShowSaved);

        _api.ClearReceivedCalls();
        page.MatchRows[1].PlayCommand.Execute(null);
        Assert.Equal([near.Id, far.Id], Queue(ui));
        Assert.Equal(far.Id, ui.Player.Current?.Track.Id);
        Assert.DoesNotContain(_api.ReceivedCalls(), c => c.GetMethodInfo().Name.StartsWith("Search"));

        foreach (var text in new[] { "2016", "ambient", "reefer", "REE001", "tídal 2016" })
        {
            ui.Shell.SearchText = text;
            await Reached(() => page.MatchRows.Count == 1 && page.MatchRows[0].Track.Id == far.Id);
        }
        page.SetFilterCommand.Execute(SearchFilter.Albums);
        await Reached(() => page.CountLine == "1 album");
        Assert.Equal("Low Tide", page.MatchCards[0].Title);
        page.SetFilterCommand.Execute(SearchFilter.All);
        await Reached(() => page.Tracks.Count == 1 && page.Albums.Count == 1 && page.Artists.Count == 1);
        ui.Shell.SearchText = "nothing like it";
        await Reached(() => page.FilteredOut is not null);
    }

    [AvaloniaFact]
    public async Task DownloadedOnlyUnderAllQueues500FromTheTrackOn()
    {
        // One download with all 1,200 tracks.
        var album = Guid.NewGuid();
        _api.Sync(DownloadScope.Album, album, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Album, ScopeId = album,
            Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
            Tracks = _tracks.Select(t => new DownloadTrackDto
            {
                Track = t, SearchText = t.Title, Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = 4,
                Link = $"http://127.0.0.1:5036/api/downloads/file/{t.Id}",
            }).ToList(),
        }));
        // The files are there already, so nothing has to download.
        var music = Directory.CreateDirectory(Path.Combine(_root, "music")).FullName;
        foreach (var t in _tracks) File.WriteAllBytes(Path.Combine(music, $"{t.Id}.flac"), [1, 2, 3, 4]);
        await _store.Download(new DownloadItem(DownloadScope.Album, album, "Reef", "Album", [], "original", null, [], DateTimeOffset.Now));
        await Reached(() => _store.LocalTracks().Count() == 1200);
        var ui = await Shell();
        var page = await Open(ui, SearchFilter.All);
        page.DownloadedOnly = true;
        await Reached(() => page.Tracks.Count == 1200);

        page.ShownTracks.ElementAt(3).PlayCommand.Execute(null);

        Assert.Equal(page.Tracks.Take(503).Select(r => r.Track.Id), Queue(ui));
        Assert.Equal(3, ui.Player.Index);
    }

    [AvaloniaFact]
    public async Task DownloadsSavedWithoutSearchTextGetItOnceWhenOnline()
    {
        var track = _tracks[0];
        await Download(track, "reef 0000 2016 ambient");
        var (store, folder) = OlderStore();
        Assert.Equal([track.Id], store.Find("reef tidal").Select(t => t.Id));
        Assert.Empty(store.Find("2016"));
        _api.ClearReceivedCalls();

        store.Offline = true;
        await store.Resume();
        _ = _api.DidNotReceiveWithAnyArgs().Sync(default, default, default!);

        store.Offline = false;
        await Reached(() => store.Find("2016").Count == 1);
        await store.Resume();
        _ = _api.Received(1).Sync(DownloadScope.Track, track.Id, "original", Arg.Any<CancellationToken>());
        _ = _api.ReceivedWithAnyArgs(1).CancelSync(default);
        Assert.Contains("2016 ambient", new DownloadFiles(folder).Load().Items.Single().Entries.Single().SearchText);
    }

    /// <param name="Folder">The folder its list is in.</param>
    private sealed record SavedStore(DownloadStore Store, string Folder);

    /// <summary>The downloads as an app from before search texts saved them, opened again.</summary>
    private SavedStore OlderStore()
    {
        var folder = Path.Combine(_root, "index");
        var files = new DownloadFiles(folder);
        var list = files.Load();
        Assert.Null(files.Save(list with { Items = list.Items.Select(i => i with { Entries = i.Entries.Select(e => e with { SearchText = null }).ToList() }).ToList() }));
        return new SavedStore(new DownloadStore(() => _api, Path.Combine(_root, "music"), folder, _files), folder);
    }

    /// <summary>The app has one list of downloads for every library, so another library's server can be asked first.</summary>
    [AvaloniaFact]
    public async Task AnotherLibrarysServerLeavesTheSearchTextToAskForAgain()
    {
        var track = _tracks[0];
        await Download(track, "reef 0000 2016 ambient");
        var (store, _) = OlderStore();
        var right = await _api.Sync(DownloadScope.Track, track.Id, "original");
        _api.ClearReceivedCalls();
        _api.Sync(DownloadScope.Track, track.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "Not found." }, HttpStatusCode.NotFound));

        await store.Resume();
        await Reached(() => _api.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(ICoralApi.Sync)));
        Assert.Equal([track.Id], store.Find("reef tidal").Select(t => t.Id));
        Assert.Empty(store.Find("2016"));

        // Back on the server the download came from.
        _api.Sync(DownloadScope.Track, track.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(right));
        await store.Resume();
        await Reached(() => store.Find("2016").Count == 1);
    }

    private async Task Download(TrackDto t, string text = "")
    {
        _api.Sync(DownloadScope.Track, t.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Track, ScopeId = t.Id,
            Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
            Tracks =
            [
                new DownloadTrackDto
                {
                    Track = t, SearchText = text, Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = 4,
                    Link = $"http://127.0.0.1:5036/api/downloads/file/{t.Id}",
                },
            ],
        }));
        await _store.Download(new DownloadItem(DownloadScope.Track, t.Id, t.Title, "Track", [], "original", null, [new DownloadEntry(t.Simple())], DateTimeOffset.Now));
        await Reached(() => _store.Local(t.Id) is not null);
    }
}
