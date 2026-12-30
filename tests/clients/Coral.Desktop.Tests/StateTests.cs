using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Settings logic and the loading, empty and error states.</summary>
public class StateTests
{
    private readonly Player _player;
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();

    public StateTests()
    {
        _player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-state-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    /// <summary>A page whose load is whatever the test says.</summary>
    private sealed class TestPage(ShellViewModel shell, Func<Task> load) : PageViewModel(shell)
    {
        public override string Heading => "Test";
        protected override Task Load() => load();
    }

    private static CoralApiException NotFound() => new(new ApiError { Error = "Not found." }, HttpStatusCode.NotFound);

    // MARK: Page states

    [Fact]
    public async Task AFastLoadShowsNoSpinner()
    {
        var page = new TestPage(_shell, () => Task.Delay(50));
        await page.EnsureLoaded();
        await Task.Delay(400);
        Assert.False(page.ShowLoading);
        Assert.True(page.ShowContent);
    }

    [Fact]
    public async Task ASlowLoadShowsTheLoadingStateAfter300ms()
    {
        var done = new TaskCompletionSource();
        var page = new TestPage(_shell, () => done.Task);
        var load = page.EnsureLoaded();
        // Polls rather than one check at 500 ms: on a busy CI runner the 300 ms continuation can run late.
        // AFastLoadShowsNoSpinner covers "not before 300 ms".
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!page.ShowLoading && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(page.ShowLoading);
        Assert.False(page.ShowContent);
        done.SetResult();
        await load;
        Assert.False(page.ShowLoading);
        Assert.True(page.ShowContent);
    }

    [Fact]
    public async Task AnUnreachableServerReadsCouldntReach()
    {
        var page = new TestPage(_shell, () => throw CoralApiException.UnreachableServer(new HttpRequestException()));
        await page.EnsureLoaded();
        Assert.Equal("Couldn’t reach the server.", page.Error);
        Assert.False(page.ShowContent);
        Assert.False(_shell.Offline); // the page's own error says it; no card on top
    }

    [Fact]
    public async Task TryAgainLoadsAgainAndClearsTheError()
    {
        var fail = true;
        var page = new TestPage(_shell, () => fail ? throw NotFound() : Task.CompletedTask);
        await page.EnsureLoaded();
        Assert.Equal("Not found.", page.Error);
        fail = false;
        await page.TryAgainCommand.ExecuteAsync(null);
        Assert.Null(page.Error);
        Assert.False(page.Retrying);
        Assert.True(page.ShowContent);
    }

    [Fact]
    public async Task AReloadThatFailsKeepsTheContentAndShowsTheOfflineCard()
    {
        var fail = false;
        var page = new TestPage(_shell, () => fail ? throw CoralApiException.UnreachableServer(new HttpRequestException()) : Task.CompletedTask);
        await page.EnsureLoaded();
        fail = true;
        await page.Reload();
        Assert.Null(page.Error);
        Assert.True(page.ShowContent);
        Assert.True(_shell.Offline);
        Assert.Equal("Can’t reach 203.0.113.5:5036.", _shell.OfflineTitle);
    }

    /// <summary>
    /// This shell lives on the test's thread: its store must not be the one the views listen to, or going offline
    /// changes another test's window from the wrong thread.
    /// </summary>
    [Fact]
    public void AShellAloneLeavesTheViewsStoreAlone() => Assert.NotSame(_shell.Downloads, DownloadStore.Current);

    [Fact]
    public void FavouritesEmptyTabCopy()
    {
        var page = new FavouritesPageViewModel(_shell);
        Assert.False(page.TabEmpty); // not before it has loaded
        page.Tab = FavouritesTab.Albums;
        Assert.Equal("No favourite albums yet. Click ♡ on any album.", page.EmptyLine);
        page.Tab = FavouritesTab.Artists;
        Assert.Equal("No favourite artists yet. Click ♡ on any artist.", page.EmptyLine);
        page.Tab = FavouritesTab.Tracks;
        Assert.Equal("No favourite tracks yet. Click ♡ in the player, on Now playing or in any track’s ··· menu.", page.EmptyLine);
    }

    [Fact]
    public async Task AnEmptyUpNextNamesTheLastTrackThatMoreLikeThisPlaysFrom()
    {
        const string plain = "The queue is empty.";
        var page = new QueuePageViewModel(_shell);
        await page.EnsureLoaded();
        // What the Queue page shows: the line as it was when the page last said it changed.
        var shown = page.UpNextEmpty;
        page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(page.UpNextEmpty)) shown = page.UpNextEmpty; };
        _player.Play([new QueueItem(Make.Track("First"), null), new QueueItem(Make.Track("Last"), null)], 1);

        _player.Autoplay = true;
        Assert.Equal("The queue is empty, playing more like Last.", shown);
        _player.Repeat = RepeatMode.All; // the queue starts again, More like this doesn't play
        Assert.Equal(plain, shown);
        _player.Repeat = RepeatMode.Off;
        Assert.Equal("The queue is empty, playing more like Last.", shown);
        _player.Autoplay = false;
        Assert.Equal(plain, shown);

        // Clear while a More like this track plays: the queue has none of the user's tracks, so none is named.
        _player.Autoplay = true;
        _player.PlayRecommendation(Make.Track("Similar"), null);
        Assert.Equal("The queue is empty, playing more like Last.", page.UpNextEmpty);
        _player.ClearQueue();
        Assert.Equal(plain, page.UpNextEmpty);
    }

    // MARK: Settings

    [Theory]
    [InlineData(30, "Active now")]
    [InlineData(5 * 60, "5 minutes ago")]
    [InlineData(60, "Active now")]
    [InlineData(2 * 3600, "2 hours ago")]
    [InlineData(3600, "1 hour ago")]
    [InlineData(30 * 3600, "Yesterday")]
    [InlineData(12 * 86_400, "12 days ago")]
    [InlineData(21 * 86_400, "3 weeks ago")]
    public void SessionTimes(int secondsAgo, string expected)
    {
        var now = DateTimeOffset.Now;
        Assert.Equal(expected, SessionsPageViewModel.Ago(now.AddSeconds(-secondsAgo), now));
    }

    [Theory]
    [InlineData(DeviceType.Web, DeviceOs.MacOS, "Web")]
    [InlineData(DeviceType.Native, DeviceOs.iOS, "iOS")]
    [InlineData(DeviceType.Native, DeviceOs.Android, "Android")]
    [InlineData(DeviceType.Native, DeviceOs.Windows, "Desktop")]
    [InlineData(DeviceType.Electron, DeviceOs.Linux, "Desktop")]
    public void SessionKinds(DeviceType type, DeviceOs os, string expected) =>
        Assert.Equal(expected, SessionsPageViewModel.Kind(new DeviceDto
        {
            Id = Guid.NewGuid(), Name = "x", Type = type, Os = os, LastSeenAt = DateTimeOffset.Now, HasActiveSession = true, IsCurrent = false,
        }));

    [Fact]
    public void FolderDetailShowsTracksOrScanProgress()
    {
        var idle = new MusicFolderDto { Id = Guid.NewGuid(), Path = "/music", TrackCount = 12480, LastScan = DateTimeOffset.Now };
        Assert.Equal("12,480 tracks", FolderScans.Detail(idle));
        var scanning = idle with
        {
            Scan = new ScanJobProgress
            {
                RequestId = Guid.NewGuid(), LibraryId = Guid.NewGuid(), LibraryName = "music", ExpectedTracks = 640, TracksAdded = 200,
                TracksUpdated = 12, TracksDeleted = 0, TracksSkipped = 0, EmbeddingsCompleted = 0, StartedAt = DateTimeOffset.Now, IsFailed = false,
            },
        };
        Assert.Equal("Scanning · 212 of 640", FolderScans.Detail(scanning));
    }

    [Fact]
    public void ChangePasswordNeedsAllThreeAndAMatch()
    {
        var page = new AccountPageViewModel(_shell) { Current = "old", New = "new-pw" };
        Assert.False(page.ChangePasswordCommand.CanExecute(null));
        page.Repeat = "new-p";
        Assert.True(page.Mismatch);
        Assert.Equal("The new passwords don’t match.", page.Footer);
        Assert.False(page.ChangePasswordCommand.CanExecute(null));
        page.Repeat = "new-pw";
        Assert.True(page.ChangePasswordCommand.CanExecute(null));
        Assert.Equal("Your other sessions stay signed in.", page.Footer);
    }

    [Fact]
    public async Task AWrongCurrentPasswordSaysSo()
    {
        _api.ChangePassword(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new CoralApiException(new ApiError { Error = "no" }, HttpStatusCode.Unauthorized)));
        var page = new AccountPageViewModel(_shell) { Current = "old", New = "a", Repeat = "a" };
        await page.ChangePasswordCommand.ExecuteAsync(null);
        Assert.Equal("The current password is wrong.", page.Footer);
        Assert.True(page.FooterIsError);
    }

    [Fact]
    public void StreamingQualityMenuSetsTheBitrate()
    {
        var page = new SettingsPageViewModel(_shell);
        var menu = page.QualityMenu();
        Assert.Equal(["Original", "320 kbps", "256 kbps", "192 kbps", "128 kbps"], menu.Select(m => m.Label));
        Assert.True(menu[0].Checked);
        menu[3].Pick!();
        Assert.Equal(192, _player.Bitrate);
        Assert.Equal(192, _shell.Prefs.Bitrate);
        Assert.Equal("192 kbps", page.Quality);
        Assert.True(page.QualityMenu()[3].Checked);
    }

    [Fact]
    public void SoundAnalysisStepperIsBoundByTheServersCores()
    {
        var page = new SoundAnalysisPageViewModel(_shell)
        {
            Status = new SoundAnalysisStatusDto
            {
                TotalTracks = 10, AnalysedTracks = 10, FailedTracks = 0, RemainingTracks = 0, Analysing = false, MaxConcurrentInstances = 2, CpuCores = 2,
            },
            AtOnce = 2,
        };
        Assert.False(page.MoreCommand.CanExecute(null));
        Assert.True(page.LessCommand.CanExecute(null));
        Assert.Equal("More is faster. It uses more of the server’s processor. The server has 2 cores.", page.Footer);
    }

    [Fact]
    public void PlaylistsSortByName()
    {
        var page = new PlaylistsPageViewModel(_shell);
        Assert.Equal(["Recently changed", "Recently added", "Name"], page.SortOrders);
        Assert.True(page.HasNewPlaylist);
    }

    [Fact]
    public void ASortPickedOnAPageIsRememberedForTheNextVisit()
    {
        var first = new PlaylistsPageViewModel(_shell);
        first.SortChoices.Single(c => c.Label == "Name").PickCommand.Execute(null);
        var again = new PlaylistsPageViewModel(_shell);
        Assert.Equal("Name", again.CurrentSort);
        Assert.Equal("Name", _shell.Prefs.Sorts!["PlaylistsPageViewModel"]);
    }

    [Fact]
    public void ARememberedMostAlbumsSortIsNowMostReleases()
    {
        _shell.SavePrefs(_shell.Prefs with { Sorts = new Dictionary<string, string> { ["ArtistsPageViewModel"] = "Most albums" } });
        Assert.Equal("Most releases", new ArtistsPageViewModel(_shell).CurrentSort);
    }

    [Fact]
    public void EmptyPlaylistsHideTheSortAndTheNewPlaylistPill()
    {
        var page = new PlaylistsPageViewModel(_shell);
        var changed = new List<string?>();
        page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        page.NoPlaylists = true;
        Assert.False(page.HasSort);
        Assert.False(page.HasNewPlaylist);
        Assert.Contains(nameof(page.HasSort), changed);
        Assert.Contains(nameof(page.HasNewPlaylist), changed);
    }
}
