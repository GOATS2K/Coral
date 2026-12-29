using System.Net;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Serves every signed link with a few bytes; counts the requests.</summary>
internal sealed class FakeFiles : HttpMessageHandler
{
    public int Requests;
    /// <summary>Thrown by the next request (once): what no handler in Fetch expects.</summary>
    public Exception? ThrowOnce;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref Requests);
        if (Interlocked.Exchange(ref ThrowOnce, null) is { } e) throw e;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) });
    }
}

/// <summary>
/// Downloads: the store, the quality dialog, menus, offline playback and Downloaded only. On the UI thread,
/// as in the app: the store's work continues on the context that created it.
/// </summary>
[Collection(nameof(Snapshots))]
public class DownloadTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-download-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeFiles _files = new();
    private readonly ICoralApi _api = Make.Api();
    private readonly DownloadStore _store;
    private readonly Player _player;
    private readonly ShellViewModel _shell;

    public DownloadTests()
    {
        _store = new DownloadStore(() => _api, Path.Combine(_root, "music"), Path.Combine(_root, "index"), _files);
        _player = new Player(new FakeEngine(), () => _api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(_root, "session")), null,
            new PreferencesStore(Path.Combine(_root, "prefs")), _store) { Api = _api };
        DownloadStore.Current = _store;
    }

    public void Dispose()
    {
        _store.Close(); // it may still be checking the folder
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private static TrackDto Full(SimpleTrackDto t) => new()
    {
        Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = t.TrackNumber, DiscNumber = t.DiscNumber,
        Artists = t.Artists, Genres = [], Favorited = false, Format = t.Format,
        Album = new SimpleAlbumDto { Id = t.Album.Id, Name = t.Album.Name, Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false },
    };

    /// <summary>The planned size of each file: null for a transcode, known only once it's on disk.</summary>
    private long? _planSize = 4;

    /// <summary>The server plans a job with a signed link per track.</summary>
    private void Plans(DownloadScope scope, Guid id, params SimpleTrackDto[] tracks) =>
        _api.Sync(scope, id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = Enum.Parse<SyncJobScope>(scope.ToString()), ScopeId = id,
            Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
            Tracks = tracks.Select(t => new DownloadTrackDto
            {
                Track = Full(t), SearchText = t.Title, Status = DownloadStatus.Ready, Container = "flac", Transcoded = false,
                FileSizeInBytes = _planSize, Link = $"http://127.0.0.1:5036/api/downloads/file/{t.Id}",
            }).ToList(),
        }));

    private static async Task Until(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    private static DownloadItem Album(Guid id, params SimpleTrackDto[] tracks) =>
        new(DownloadScope.Album, id, "Album", "Album", [id], "original", null, tracks.Select(t => new DownloadEntry(t)).ToList(), DateTimeOffset.Now);

    [AvaloniaFact]
    public async Task AnAlbumDownloadsEveryTrackToTheLocation()
    {
        var id = Guid.NewGuid();
        var tracks = new[] { Make.Track("A", id), Make.Track("B", id) };
        Plans(DownloadScope.Album, id, tracks);
        await _store.Download(Album(id, tracks));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);

        Assert.All(tracks, t => Assert.True(File.Exists(_store.Local(t.Id))));
        Assert.StartsWith(Path.Combine(_root, "music"), _store.Local(tracks[0].Id));
        Assert.Equal(2, _files.Requests);
        Assert.False(_store.Busy);
        Assert.True(_store.HasLocal(DownloadScope.Album, id));
        Assert.True(_store.HasLocal(DownloadScope.Artist, tracks[0].Artists[0].Id));
    }

    [AvaloniaFact]
    public async Task TheIndexSurvivesARestart()
    {
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);

        var again = new DownloadStore(() => _api, Path.Combine(_root, "music"), Path.Combine(_root, "index"), _files);
        Assert.Equal(DownloadState.Downloaded, again.State(DownloadScope.Album, id));
        Assert.NotNull(again.Local(t.Id));
    }

    [AvaloniaFact]
    public async Task RemoveDeletesOnlyFilesNoOtherDownloadNeeds()
    {
        var album = Guid.NewGuid();
        var shared = Make.Track("Shared", album);
        var only = Make.Track("Only", album);
        Plans(DownloadScope.Album, album, shared, only);
        Plans(DownloadScope.Track, shared.Id, shared);
        await _store.Download(Album(album, shared, only));
        await _store.Download(new DownloadItem(DownloadScope.Track, shared.Id, "Shared", "Track", [album], "original", null, [new DownloadEntry(shared)], DateTimeOffset.Now));
        await Until(() => _store.State(DownloadScope.Album, album) == DownloadState.Downloaded && _store.State(DownloadScope.Track, shared.Id) == DownloadState.Downloaded);

        var onlyFile = _store.Local(only.Id)!;
        await _store.Remove($"{DownloadScope.Album}:{album}");
        Assert.False(File.Exists(onlyFile));
        Assert.NotNull(_store.Local(shared.Id));
        Assert.Equal(DownloadState.None, _store.State(DownloadScope.Album, album));
    }

    [AvaloniaFact]
    public async Task RemoveAllEmptiesTheStore()
    {
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        var file = _store.Local(t.Id)!;

        await _store.RemoveAll();
        Assert.Empty(_store.Items);
        Assert.False(File.Exists(file));
        Assert.Equal(0, _store.BytesOnDisk);
    }

    [AvaloniaFact]
    public async Task MoveToTakesTheFilesAlong()
    {
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);

        var folder = Path.Combine(_root, "elsewhere");
        await _store.MoveTo(folder);
        Assert.Equal(folder, _store.Location);
        await Until(() => _store.Local(t.Id)?.StartsWith(folder) == true);
        Assert.StartsWith(folder, _store.Local(t.Id));
        Assert.Equal(DownloadState.Downloaded, _store.State(DownloadScope.Album, id));
    }

    /// <summary>A configurable folder; one Coral can't write changes nothing.</summary>
    [AvaloniaFact]
    public async Task MovingToAFolderCoralCantWriteChangesNothing()
    {
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        var before = _store.Location;
        var blocker = Path.Combine(_root, "a-file");
        File.WriteAllText(blocker, "");

        Assert.NotNull(await _store.MoveTo(Path.Combine(blocker, "music")));
        Assert.Equal(before, _store.Location);
        Assert.StartsWith(before, _store.Local(t.Id));
    }

    /// <summary>An unplugged drive: downloading waits (nothing fails, the list is kept) and goes on once it's back.</summary>
    [AvaloniaFact]
    public async Task AnUnavailableFolderPausesDownloadsUntilItsBack()
    {
        DownloadStore.LocationRetry = TimeSpan.FromMilliseconds(100);
        var music = Path.Combine(_root, "music");
        Directory.CreateDirectory(_root);
        File.WriteAllText(music, ""); // "music" is a file: the folder can't be made, as on a missing drive
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.LocationProblem is not null);
        Assert.NotEqual(DownloadState.Downloaded, _store.State(DownloadScope.Album, id));
        Assert.DoesNotContain(_store.Items.SelectMany(i => i.Entries), e => e.Status == "Failed" || e.Error is not null);
        Assert.Single(_store.Items);

        File.Delete(music); // plugged back in
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        Assert.Null(_store.LocationProblem);
    }

    /// <summary>A folder Coral can't write, and a custom one: the line stays until the next Change…; Use default moves back.</summary>
    [AvaloniaFact]
    public async Task AnUnwritableChoiceSaysSoUntilTheNextChange()
    {
        var page = new DownloadsPageViewModel(_shell);
        Assert.True(page.HasUseDefault); // the tests' folder isn't ~/Music/Coral
        Assert.False(page.HasLocationError);
        var blocker = Path.Combine(_root, "Shared");
        Directory.CreateDirectory(_root);
        File.WriteAllText(blocker, "");

        page.ChangeLocation(Path.Combine(blocker, "x", "Coral") + Path.DirectorySeparatorChar);
        await Until(() => page.HasLocationError);
        Assert.Equal("Coral can’t write to “Coral”. Choose another folder.", page.LocationError);
        Assert.Equal(Path.Combine(_root, "music"), _store.Location);

        page.ChangeLocation(Path.Combine(_root, "elsewhere"));
        await Until(() => !page.HasLocationError);
        Assert.Null(page.LocationError);
        Assert.Equal(Path.Combine(_root, "elsewhere"), _store.Location);
    }

    /// <summary>A missing folder: the notice, the error line and "Paused · …" clear by themselves.</summary>
    [AvaloniaFact]
    public async Task AMissingFolderShowsPausedAndClearsByItself()
    {
        DownloadStore.LocationRetry = TimeSpan.FromMilliseconds(100);
        var music = Path.Combine(_root, "music");
        Directory.CreateDirectory(_root);
        File.WriteAllText(music, "");
        var page = new DownloadsPageViewModel(_shell);
        var id = Guid.NewGuid();
        var (a, b) = (Make.Track("A", id), Make.Track("B", id));
        Plans(DownloadScope.Album, id, a, b);
        await _store.Download(Album(id, a, b));
        await Until(() => page.IsPaused);
        Assert.Null(page.LocationError); // the notice says it once
        Assert.StartsWith("Downloads paused. Coral can’t save to ", page.PausedNotice);
        Assert.EndsWith(". Connect the drive or choose another folder.", page.PausedNotice);
        Assert.Equal("Paused · 0 of 2 downloaded", page.Current!.Status);
        Assert.Equal("", page.Current.TimeLeft);

        File.Delete(music);
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        Assert.False(page.IsPaused);
        Assert.Null(page.LocationError);
    }

    /// <summary>An exception no handler expects used to end the worker until a restart.</summary>
    [AvaloniaFact]
    public async Task AnUnexpectedFailureDoesntStopDownloading()
    {
        DownloadStore.LocationRetry = TimeSpan.FromMilliseconds(100);
        _files.ThrowOnce = new InvalidOperationException("boom");
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        Assert.Equal(2, _files.Requests);
    }

    /// <summary>While the folder can't be read, finished downloads stay finished (and aren't fetched again).</summary>
    [AvaloniaFact]
    public async Task AnUnreadableFolderKeepsFinishedDownloadsFinished()
    {
        if (OperatingSystem.IsWindows()) return; // Unix permissions
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        var folder = _store.Location;
        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            await _store.Download(Album(Guid.NewGuid())); // anything that changes the list reads the folder again
            Assert.Equal(DownloadState.Downloaded, _store.State(DownloadScope.Album, id));
            Assert.NotNull(_store.Local(t.Id));
        }
        finally
        {
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Assert.Equal(1, _files.Requests);
    }

    /// <summary>A transcode's row used to read "0 KB"; its size is the file's once it's on disk.</summary>
    [AvaloniaFact]
    public async Task ATranscodesSizeIsItsFilesOnDisk()
    {
        _planSize = null;
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        Assert.Equal(4, _store.Size(_store.Find(DownloadScope.Album, id)!));
    }

    [Theory]
    [InlineData("/Volumes/Archive/Coral", "/Volumes/Archive/Coral")]
    [InlineData("/private/tmp/claude-501/s/958599320595/scratchpad/downloads", "/private/…/downloads")]
    [InlineData(@"D:\Music\Somewhere\Very\Deep\Inside\The\Drive\Coral", @"D:\…\Coral")]
    public void ThePausedNoticeShortensLongPaths(string path, string shown) => Assert.Equal(shown, DownloadsPageViewModel.ShortPath(path));

    /// <summary>A saved file is recorded with its size and a Downloaded status, and a restart with the
    /// folder away keeps it downloaded (no fetching again once it's back).</summary>
    [AvaloniaFact]
    public async Task ARestartWithTheFolderAwayKeepsFinishedDownloads()
    {
        _planSize = null; // a transcode: the size is known only once saved
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        var entry = _store.Find(DownloadScope.Album, id)!.Entries.Single();
        Assert.Equal(DownloadEntry.Downloaded, entry.Status);
        Assert.Equal(4, entry.Size);

        var music = _store.Location;
        Directory.Move(music, music + ".away"); // unplugged
        var files = new FakeFiles();
        var restarted = new DownloadStore(() => _api, music, Path.Combine(_root, "index"), files);
        Assert.Equal(DownloadState.Downloaded, restarted.State(DownloadScope.Album, id));
        Assert.Equal(4, restarted.Size(restarted.Find(DownloadScope.Album, id)!));
        Assert.Equal(4, restarted.BytesOnDisk);
        Directory.Move(music + ".away", music);
        await restarted.Resume();
        await Task.Delay(200);
        Assert.Equal(0, files.Requests);
    }

    /// <summary>A chosen folder that held downloads and was deleted isn't made again empty; opening Downloads says so.</summary>
    [AvaloniaFact]
    public async Task ADeletedFolderIsntMadeAgainAndOpeningDownloadsSaysSo()
    {
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        Plans(DownloadScope.Album, id, t);
        await _store.Download(Album(id, t));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);
        Directory.Delete(_store.Location, recursive: true);

        var page = new DownloadsPageViewModel(_shell);
        await Until(() => page.IsPaused);
        Assert.False(Directory.Exists(_store.Location));
    }

    /// <summary>The line for a folder Coral can't write stays until the next Change, across pages.</summary>
    [AvaloniaFact]
    public async Task TheUnwritableLineOutlivesThePage()
    {
        Directory.CreateDirectory(_root);
        var blocker = Path.Combine(_root, "Shared");
        File.WriteAllText(blocker, "");
        new DownloadsPageViewModel(_shell).ChangeLocation(Path.Combine(blocker, "x"));
        await Until(() => _store.Refused is not null);
        Assert.Equal("Coral can’t write to “x”. Choose another folder.", new DownloadsPageViewModel(_shell).LocationError);
        new DownloadsPageViewModel(_shell).ChangeLocation(Path.Combine(_root, "fine"));
        await Until(() => _store.Refused is null);
        Assert.Null(new DownloadsPageViewModel(_shell).LocationError);
    }

    // MARK: Quality dialog

    private static SimpleTrackDto Flac(string title) =>
        Make.Track(title) with { Format = new AudioFormatDto { Codec = "flac", BitDepth = 24, SampleRate = 44100, Bitrate = 2000 } };

    private static SimpleTrackDto Mp3(string title) =>
        Make.Track(title) with { Format = new AudioFormatDto { Codec = "mp3", SampleRate = 44100, Bitrate = 320 } };

    [AvaloniaFact]
    public void LosslessMusicOffersOriginalAndAac()
    {
        var dialog = new DownloadQualityDialog("Album", [Flac("A"), Flac("B")], null, _ => { });
        Assert.Equal("Download Album", dialog.Title);
        Assert.StartsWith("2 tracks", dialog.Subtitle);
        Assert.Equal(["Original quality", "AAC 320 kbps"], dialog.Options.Select(o => o.Title));
        Assert.Equal("FLAC • 24-bit / 44.1kHz", dialog.Options[0].Detail);
        Assert.Equal("Converts lossless tracks", dialog.Options[1].Detail);
        Assert.True(dialog.Options[0].Selected);
    }

    [AvaloniaFact]
    public void MixedCodecsReadMixed() =>
        Assert.Equal("FLAC • Mixed", DownloadFormat.Line([Flac("A"), Flac("B") with { Format = new AudioFormatDto { Codec = "flac", BitDepth = 16, SampleRate = 44100, Bitrate = 900 } }]));

    [AvaloniaFact]
    public void LossyMusicOffersOriginalOnly()
    {
        var dialog = new DownloadQualityDialog("Album", [Mp3("A")], null, _ => { });
        Assert.Equal(["Original quality"], dialog.Options.Select(o => o.Title));
    }

    [AvaloniaFact]
    public void ConfirmStartsWithTheChosenQuality()
    {
        string? chosen = null;
        var dialog = new DownloadQualityDialog("Album", [Flac("A")], null, q => chosen = q);
        dialog.ChooseCommand.Execute(dialog.Options[1]);
        Assert.False(dialog.Options[0].Selected);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal("aac:320", chosen);
    }

    [AvaloniaFact]
    public async Task AskShowsTheDialogAndASavedQualityStartsAtOnce()
    {
        var album = Guid.NewGuid();
        var t = Flac("A");
        Plans(DownloadScope.Album, album, t);
        _shell.StartDownload(DownloadScope.Album, album, "Album", "Album", [album], [t]);
        Assert.IsType<DownloadQualityDialog>(_shell.Modal);
        Assert.Empty(_store.Items);

        _shell.Modal = null;
        _shell.SavePrefs(_shell.Prefs with { NewDownloads = DownloadQuality.Aac320 });
        _shell.StartDownload(DownloadScope.Album, album, "Album", "Album", [album], [t]);
        Assert.Null(_shell.Modal);
        await Until(() => _store.Items.Count > 0);
        Assert.Equal("aac:320", Assert.Single(_store.Items).Quality);
    }

    [AvaloniaFact]
    public async Task Aac320KeepsLossyMusicAsItIs()
    {
        var album = Guid.NewGuid();
        Plans(DownloadScope.Album, album, Mp3("A"));
        _shell.SavePrefs(_shell.Prefs with { NewDownloads = DownloadQuality.Aac320 });
        _shell.StartDownload(DownloadScope.Album, album, "Album", "Album", [album], [Mp3("A")]);
        await Until(() => _store.Items.Count > 0);
        Assert.Equal("original", Assert.Single(_store.Items).Quality);
    }

    // MARK: Menus

    [AvaloniaFact]
    public async Task ADownloadedTrackOffersRemoveDownload()
    {
        var t = Make.Track("A");
        var target = new TrackTarget(t);
        Assert.Equal("Download", _shell.DownloadEntry(target).Label);

        Plans(DownloadScope.Track, t.Id, t);
        await _store.Download(new DownloadItem(DownloadScope.Track, t.Id, "A", "Track", [], "original", null, [new DownloadEntry(t)], DateTimeOffset.Now));
        await Until(() => _store.Local(t.Id) is not null);
        var entry = _shell.DownloadEntry(target);
        Assert.Equal("Remove download", entry.Label);
        entry.Pick!();
        await Until(() => _store.Local(t.Id) is null);
    }

    // MARK: Offline

    [AvaloniaFact]
    public async Task OfflinePlaysOnlyDownloadedTracksFromTheirFiles()
    {
        var album = Guid.NewGuid();
        var here = Make.Track("Here", album);
        var missing = Make.Track("Missing", album);
        Plans(DownloadScope.Track, here.Id, here);
        await _store.Download(new DownloadItem(DownloadScope.Track, here.Id, "Here", "Track", [], "original", null, [new DownloadEntry(here)], DateTimeOffset.Now));
        await Until(() => _store.Local(here.Id) is not null);

        _shell.Offline = true;
        Assert.True(_store.Offline);
        Assert.True(_store.Missing(new TrackTarget(missing)));
        Assert.False(_store.Missing(new TrackTarget(here)));
        Assert.False(_store.Missing(new AlbumTarget(album, "Album", [], null)));

        _shell.Play([missing, here], 0, null);
        Assert.Equal(here.Id, _player.Current?.Track.Id);
    }

    [AvaloniaFact]
    public void OnlineNothingIsMissing()
    {
        Assert.False(_store.Missing(new TrackTarget(Make.Track("A"))));
    }

    [AvaloniaFact]
    public void ThePillReplacesTheCardWhenThereAreDownloads()
    {
        _shell.Offline = true;
        Assert.True(_shell.ShowOfflinePill);
        Assert.False(_shell.ShowOfflineCard);
        Assert.Contains("Only downloaded music plays until Coral reaches the server.", _shell.OfflineExplanation);
    }

    // MARK: Downloaded only

    private static SimpleAlbumDto AlbumDto(Guid id, string name) =>
        new() { Id = id, Name = name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false };

    [AvaloniaFact]
    public async Task DownloadedOnlyWithNothingDownloadedSaysHowToSeeEverything()
    {
        _api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([AlbumDto(Guid.NewGuid(), "Not here")]));
        var albums = new AlbumsPageViewModel(_shell);
        await albums.EnsureLoaded();
        Assert.Null(albums.FilteredOut);
        albums.DownloadedOnly = true;
        Assert.Equal(new FilterEmpty("Nothing downloaded yet", "Show all albums"), albums.FilteredOut);
        albums.ShowEverythingCommand.Execute(null);
        Assert.False(albums.DownloadedOnly);
        Assert.Null(albums.FilteredOut);

        var album = AlbumDto(Guid.NewGuid(), "Somewhere");
        _api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            Artists = [], Albums = [album], Tracks = [], TotalArtists = 0, TotalAlbums = 1, TotalTracks = 0,
        }));
        // Turned on after the results came in, as in the app.
        var search = new SearchPageViewModel(_shell);
        search.Query = "some";
        await Until(() => search.Albums.Count == 1);
        search.DownloadedOnly = true;
        await Until(() => search.FilteredOut is not null);
        Assert.Equal(new FilterEmpty("Nothing downloaded matches “some”", "Show everything"), search.FilteredOut);
        Assert.Null(search.NoResults);
        search.ShowEverythingCommand.Execute(null);
        await Until(() => search.Albums.Count == 1);
        Assert.Null(search.FilteredOut);
    }

    [AvaloniaFact]
    public async Task SearchShowsATopResultThatIsAllThereIs()
    {
        var album = AlbumDto(Guid.NewGuid(), "Alone");
        _api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            TopResult = new SearchTopResult { Kind = SearchResultKind.Album, Album = album },
            Artists = [], Albums = [], Tracks = [], TotalArtists = 0, TotalAlbums = 0, TotalTracks = 0,
        }));
        var search = new SearchPageViewModel(_shell);
        search.Query = "alone";
        await Until(() => search.Top is not null);
        Assert.True(search.ShowTopRow);
        Assert.False(search.ShowTracks);
        Assert.Null(search.NoResults);
    }

    [AvaloniaFact]
    public async Task DownloadedOnlyListsWhatsOnThisComputerAndIsRemembered()
    {
        var kept = Guid.NewGuid();
        var other = Guid.NewGuid();
        var t = Make.Track("A", kept);
        _api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([AlbumDto(kept, "Kept"), AlbumDto(other, "Other")]));
        Plans(DownloadScope.Album, kept, t);
        await _store.Download(Album(kept, t));
        await Until(() => _store.State(DownloadScope.Album, kept) == DownloadState.Downloaded);

        var page = new AlbumsPageViewModel(_shell) { ListView = true };
        await page.EnsureLoaded();
        Assert.Equal(2, page.ListRows.Count);
        Assert.Equal("Sort and filter", page.SortLabel);

        page.DownloadedOnly = true;
        Assert.Equal(["Kept"], page.ListRows.Select(r => r.Title));
        Assert.Equal("Sort and filter, Downloaded only on", page.SortLabel);

        // Per screen: Artists keeps its own switch; Albums remembers.
        Assert.False(new ArtistsPageViewModel(_shell).DownloadedOnly);
        Assert.True(new AlbumsPageViewModel(_shell).DownloadedOnly);
        Assert.Contains("Albums", new PreferencesStore(Path.Combine(_root, "prefs")).Load().DownloadedOnly!);
    }

    [AvaloniaFact]
    public void HomeAndAlbumPagesAreNeverFiltered()
    {
        Assert.False(new HomePageViewModel(_shell).HasDownloadedOnly);
        Assert.False(new AlbumPageViewModel(_shell, Guid.NewGuid()).HasDownloadedOnly);
        Assert.True(new SearchPageViewModel(_shell).HasDownloadedOnly);
    }

    [AvaloniaFact]
    public async Task ADownloadedAlbumStillPlaysOffline()
    {
        var id = Guid.NewGuid();
        var tracks = new[] { Make.Track("A", id), Make.Track("B", id) };
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false, Tracks = tracks, Genres = [],
        }));
        Plans(DownloadScope.Album, id, tracks);
        await _store.Download(Album(id, tracks));
        await Until(() => _store.State(DownloadScope.Album, id) == DownloadState.Downloaded);

        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        _shell.Offline = true;
        Assert.Equal(2, page.Download!.LocalCount);
        Assert.True(page.Download.CanPlay);
        Assert.Equal("2021 · 2 of 2 tracks downloaded", page.Details);
    }

    // MARK: Offline rules shared with web and iOS

    [AvaloniaFact]
    public void AGreyedTrackSaysItIsntDownloaded()
    {
        var t = Make.Track("Lost");
        var row = new TrackRowViewModel(t, 0, null, null, () => _shell.Play([t], 0, null));
        _shell.Offline = true;
        row.PlayCommand.Execute(null);
        Assert.Null(_player.Current);
        Assert.Equal("Lost isn’t downloaded", _shell.Toast?.Line);
        Assert.Equal("It’ll play when you’re back online.", _shell.Toast?.Detail);
        Assert.True(_shell.Toast!.HasIcon);
    }

    [AvaloniaFact]
    public async Task PlayOnAnAlbumWithNothingDownloadedSaysSo()
    {
        var id = Guid.NewGuid();
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false,
            Tracks = [Make.Track("A", id)], Genres = [],
        }));
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        _shell.Offline = true;
        page.PlayOrPauseCommand.Execute(null);
        Assert.Equal("Nothing here is downloaded", _shell.Toast?.Text);
        _shell.Toast = null;
        page.ShufflePlayCommand.Execute(null);
        Assert.Equal("Nothing here is downloaded", _shell.Toast?.Text);
        _shell.Toast = null;
        page.Download!.ClickCommand.Execute(null);
        Assert.Equal("You’re offline", _shell.Toast?.Text);
        Assert.Null(_player.Current);
    }

    /// <summary>The signature in a download link opens the file with no sign-in: it stays out of the log.</summary>
    [AvaloniaFact]
    public async Task ABadLinkIsLoggedWithoutItsSignature()
    {
        var id = Guid.NewGuid();
        var track = Make.Track("A", id);
        _api.Sync(DownloadScope.Album, id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Album, ScopeId = id, Delivery = "original", Quality = "original",
            Status = SyncJobStatus.Ready,
            Tracks =
            [
                new DownloadTrackDto
                {
                    Track = Full(track), SearchText = "A", Status = DownloadStatus.Ready, Container = "flac", Transcoded = false,
                    Link = "http://[bad/file/1?expires=9&signature=secret",
                },
            ],
        }));
        var stderr = Console.Error;
        var log = new StringWriter();
        Console.SetError(TextWriter.Synchronized(log));
        try
        {
            await _store.Download(Album(id, track));
            await Until(() => _store.Items is [{ Entries: [{ Error: not null }] }]);
        }
        finally
        {
            Console.SetError(stderr);
        }
        Assert.Contains($"a bad link for track {track.Id}", log.ToString());
        Assert.DoesNotContain("secret", log.ToString());
    }

    private sealed class BrokenDisk(string directory) : DownloadFiles(directory)
    {
        public override string? Unwritable(string folder, bool create = true) => throw new InvalidOperationException("a bug");
    }

    /// <summary>The move runs in the worker, and what it throws comes back to the click.</summary>
    [AvaloniaFact]
    public async Task UseDefaultThatFailsSaysSoAndKeepsTheFolder()
    {
        var music = Path.Combine(_root, "other-music");
        var store = new DownloadStore(() => _api, music, new BrokenDisk(Path.Combine(_root, "broken")), _files, TimeProvider.System);
        var ui = await ViewShell.Create(_api, name: "use-default", downloads: store);
        var toasts = new List<string>();
        ui.Shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Toast) && ui.Shell.Toast is { } toast) toasts.Add(toast.Text);
        };
        try
        {
            new DownloadsPageViewModel(ui.Shell).UseDefaultCommand.Execute(null);
            await Until(() => toasts.Count > 0);
            Assert.Equal("Something went wrong.", Assert.Single(toasts));
            Assert.Equal(music, store.Location);
            Assert.Null(ui.Shell.Prefs.DownloadLocation);
        }
        finally
        {
            store.Close();
        }
    }

    /// <summary>The stop square is a click as any other: when it fails, a toast says so.</summary>
    [AvaloniaFact]
    public async Task AStopOnTheAlbumPageThatFailsSaysSo()
    {
        var id = Guid.NewGuid();
        var track = Make.Track("A", id);
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false, Tracks = [track], Genres = [],
        }));
        // The server is still making the file, so the download stays unfinished.
        _api.Sync(DownloadScope.Album, id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Album, ScopeId = id, Delivery = "original", Quality = "original",
            Status = SyncJobStatus.Ready,
            Tracks = [new DownloadTrackDto { Track = Full(track), SearchText = "A", Status = DownloadStatus.Failed, Container = "flac", Transcoded = false }],
        }));
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        await _store.Download(Album(id, track));
        await Until(() => _store.Items is [{ JobId: not null }] && page.Download!.State == DownloadState.Downloading);

        // Stop cancels the server's job, and that breaks.
        _api.Base.Returns(_ => throw new InvalidOperationException("a bug"));
        page.Download!.ClickCommand.Execute(null);
        await Until(() => _shell.Toast is not null);
        Assert.Equal("Something went wrong.", _shell.Toast!.Text);
    }

    [AvaloniaFact]
    public void NewPlaylistOfflineSaysWhy()
    {
        _shell.Offline = true;
        _shell.NewPlaylistCommand.Execute(null);
        Assert.Null(_shell.Modal);
        Assert.Equal("You’re offline", _shell.Toast?.Text);
        Assert.Equal("You can make playlists when you’re back online.", _shell.Toast?.Detail);
    }

    [AvaloniaFact]
    public async Task RecentlyPlayedAndTracksGreyWhenNothingIsDownloaded()
    {
        _api.FavoritesSummary(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new FavoritesSummaryDto { Tracks = 0, Albums = 0, Artists = 0 }));
        _api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>([]));
        _api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RecentlyPlayedDto>>([]));
        _api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            Artists = [], Albums = [], Tracks = [], TotalArtists = 0, TotalAlbums = 0, TotalTracks = 12,
        }));
        var page = new PlaylistsPageViewModel(_shell);
        await page.EnsureLoaded();
        Assert.Equal(["Favourites", "Recently played", "Tracks", "Mixes"], page.Library.Select(c => c.Title));
        Assert.All(page.Library, c => Assert.False(c.Dimmed));

        _shell.Offline = true;
        Assert.False(page.Library[0].Dimmed);
        Assert.True(page.Library[1].Dimmed);
        Assert.True(page.Library[2].Dimmed);
        Assert.True(page.Library[3].Dimmed);
        page.Library[2].OpenCommand.Execute(null);
        Assert.Equal("Nothing here is downloaded", _shell.Toast?.Text);
    }
}
