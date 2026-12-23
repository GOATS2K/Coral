using Avalonia.Headless.XUnit;
using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Hide a track from recommendations (menu, toast, player, Settings).</summary>
public class HiddenTracksTests
{
    private readonly FakeEngine _engine = new();
    private readonly Player _player;
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();

    public HiddenTracksTests()
    {
        _player = new Player(_engine, () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-hidden-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static IReadOnlyList<string> Labels(IReadOnlyList<MenuEntry> menu) => menu.Select(m => m.IsSeparator ? "—" : m.Label).ToList();

    private static ExcludedTrackDto Excluded(SimpleTrackDto t, int minutesAgo = 0) =>
        new() { Track = t, Artworks = null, ExcludedAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo) };

    private void ServerHides(params SimpleTrackDto[] tracks) =>
        _api.ExcludedTracks(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ExcludedTrackDto>>(tracks.Select(t => Excluded(t)).ToList()));

    private static CoralApiException Error(HttpStatusCode? status) => new(new ApiError { Error = "nope" }, status);

    [Fact]
    public async Task TheMenuEndsWithDontRecommendOrRecommendAgainOnAHiddenTrack()
    {
        var a = Make.Track("A");
        var b = Make.Track("B");
        ServerHides(b);
        await _shell.LoadExcludedTracks();

        var menuA = _shell.TrackMenu(new TrackTarget(a));
        Assert.Equal(["—", "Track details", "Don’t recommend this track"], Labels(menuA).TakeLast(3));
        Assert.True(menuA[^1].Wide);
        Assert.Equal(Coral.Desktop.Theme.Icons.NoRecommend, menuA[^1].Icon);
        var menuB = _shell.TrackMenu(new TrackTarget(b));
        Assert.Equal("Recommend this track again", menuB[^1].Label);
        Assert.Equal(Coral.Desktop.Theme.Icons.Sparkle, menuB[^1].Icon);
        Assert.Equal("1", _shell.ExcludedCount);
    }

    [Fact]
    public void TheItemComesBeforeRemoveFromPlaylistAndRemoveFromQueue()
    {
        var t = Make.Track("A");
        var playlist = Labels(_shell.TrackMenu(new TrackTarget(t, PlaylistId: Guid.NewGuid(), PlaylistTrackId: Guid.NewGuid())));
        Assert.Equal(["Don’t recommend this track", "—", "Remove from playlist"], playlist.TakeLast(3));
        var queue = Labels(_shell.TrackMenu(new TrackTarget(t, QueueId: Guid.NewGuid())));
        Assert.Equal(["Don’t recommend this track", "—", "Remove from queue"], queue.TakeLast(3));
    }

    [Fact]
    public async Task ThePlayerBarMenuHasTheItemToo()
    {
        var a = Make.Track("A");
        var b = Make.Track("B");
        ServerHides(b);
        await _shell.LoadExcludedTracks();
        Assert.Contains("Don’t recommend this track", Labels(_shell.PlayerBarMenu(a)));
        Assert.Contains("Recommend this track again", Labels(_shell.PlayerBarMenu(b)));
    }

    [Fact]
    public async Task HidingShowsTheToastAndUndoRecommendsAgain()
    {
        var t = Make.Track("A");
        await _shell.HideFromRecommendations(t);
        await _api.Received(1).ExcludeTrack(t.Id, Arg.Any<CancellationToken>());
        Assert.True(_shell.IsExcluded(t.Id));
        Assert.Equal("Hidden from recommendations", _shell.Toast?.Text);
        Assert.True(_shell.Toast!.HasUndo);
        Assert.Equal("1", _shell.ExcludedCount);

        await _shell.UndoToastCommand.ExecuteAsync(null);
        await _api.Received(1).IncludeTrack(t.Id, Arg.Any<CancellationToken>());
        Assert.False(_shell.IsExcluded(t.Id));
        Assert.Equal("", _shell.ExcludedCount);
    }

    [Fact]
    public async Task RecommendAgainShowsTheToastAndUndoHidesAgain()
    {
        var t = Make.Track("A");
        ServerHides(t);
        await _shell.LoadExcludedTracks();
        _shell.TrackMenu(new TrackTarget(t))[^1].Pick!();
        await _api.Received(1).IncludeTrack(t.Id, Arg.Any<CancellationToken>());
        Assert.Equal("Recommended again", _shell.Toast?.Text);
        Assert.False(_shell.IsExcluded(t.Id));

        await _shell.UndoToastCommand.ExecuteAsync(null);
        await _api.Received(1).ExcludeTrack(t.Id, Arg.Any<CancellationToken>());
        Assert.True(_shell.IsExcluded(t.Id));
    }

    [Fact]
    public async Task RecommendAgainOnATrackTheServerNoLongerHidesStillClearsIt()
    {
        var t = Make.Track("A");
        ServerHides(t);
        await _shell.LoadExcludedTracks();
        _api.IncludeTrack(t.Id, Arg.Any<CancellationToken>()).ThrowsAsync(Error(HttpStatusCode.NotFound));
        Assert.True(await _shell.RecommendAgain(t));
        Assert.False(_shell.IsExcluded(t.Id));
    }

    [Fact]
    public async Task HidingDropsTheTrackFromMoreLikeThisAndItsUnplayedAutoplayItems()
    {
        var a = Make.Track("A");
        var x = Make.Track("X");
        var y = Make.Track("Y");
        _player.Play([new QueueItem(x, null), new QueueItem(a, null), new QueueItem(x, null, Auto: true), new QueueItem(y, null, Auto: true), new QueueItem(x, null)]);
        _player.Recommendations = [y, x];

        await _shell.HideFromRecommendations(x);

        Assert.Equal([y.Id], _player.Recommendations.Select(r => r.Id));
        // The playing X and the user's own X stay; the autoplay X goes.
        Assert.Equal(["X", "A", "Y", "X"], _player.Queue.Select(q => q.Track.Title));
        Assert.Equal([false, false, true, false], _player.Queue.Select(q => q.Auto));
        Assert.Equal("X", _player.Current?.Track.Title);
    }

    [Fact]
    public async Task ControllingAnotherDeviceSendsRemoveForTheAutoplayItems()
    {
        var a = Make.Track("A");
        var x = Make.Track("X");
        _player.Play([new QueueItem(a, null), new QueueItem(x, null, Auto: true), new QueueItem(x, null, Auto: true)]);
        var autoIds = _player.Queue.Where(q => q.Auto).Select(q => q.Id).ToList();
        var sent = new List<PlaybackCommandDto>();
        _player.Remote = sent.Add;

        await _shell.HideFromRecommendations(x);

        var remove = Assert.Single(sent);
        Assert.Equal(PlaybackCommandKind.Remove, remove.Kind);
        Assert.Equal(autoIds, remove.ItemIds);
    }

    [Fact]
    public async Task AFailedCallChangesNothingAndShowsNoToast()
    {
        var a = Make.Track("A");
        var x = Make.Track("X");
        _player.Play([new QueueItem(a, null), new QueueItem(x, null, Auto: true)]);
        _player.Recommendations = [x];
        _api.ExcludeTrack(x.Id, Arg.Any<CancellationToken>()).ThrowsAsync(Error(HttpStatusCode.InternalServerError));

        await _shell.HideFromRecommendations(x);

        Assert.False(_shell.IsExcluded(x.Id));
        Assert.Null(_shell.Toast);
        Assert.Equal([x.Id], _player.Recommendations.Select(r => r.Id));
        Assert.Equal(2, _player.Queue.Count);
    }

    // On the UI thread: other tests' windows listen to the same DownloadStore.Current.
    [AvaloniaFact]
    public async Task OfflineTheItemIsGreyedAndItsClickExplainsWithoutCallingTheServer()
    {
        var t = Make.Track("A");
        _shell.Offline = true;
        var item = _shell.TrackMenu(new TrackTarget(t))[^1];
        Assert.True(item.Greyed);
        Assert.NotNull(item.Pick);
        item.Pick!();
        Assert.Equal("You’re offline", _shell.Toast?.Text);
        Assert.Equal("You can change recommendations when you’re back online.", _shell.Toast?.Detail);
        Assert.True(_shell.Toast!.HasIcon);
        await _api.DidNotReceive().ExcludeTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        Assert.False(await _shell.RecommendAgain(t));
        await _api.DidNotReceive().IncludeTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    // On the UI thread: other tests' windows listen to the same DownloadStore.Current.
    [AvaloniaFact]
    public async Task OfflineTheSettingsRowExplainsInsteadOfOpening()
    {
        var settings = new SettingsPageViewModel(_shell);
        _shell.Navigate(settings);
        _shell.Offline = true;
        settings.OpenHiddenTracksCommand.Execute(null);
        Assert.Same(settings, _shell.CurrentPage);
        Assert.Equal("You’re offline", _shell.Toast?.Text);

        _shell.Offline = false;
        settings.OpenHiddenTracksCommand.Execute(null);
        Assert.IsType<HiddenTracksPageViewModel>(_shell.CurrentPage);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ThePageListsNewestFirstAndRecommendAgainTakesTheRowAway()
    {
        var a = Make.Track("A");
        var b = Make.Track("B");
        ServerHides(a, b);
        await _shell.LoadExcludedTracks();
        var page = new HiddenTracksPageViewModel(_shell);
        await page.EnsureLoaded();
        Assert.Equal(["A", "B"], page.Rows.Select(r => r.Title));
        Assert.Equal("Artist · Album", page.Rows[0].Line);
        Assert.True(page.HasRows);
        Assert.False(page.IsEmpty);

        await page.Rows[0].RecommendAgainCommand.ExecuteAsync(null);
        Assert.Equal(["B"], page.Rows.Select(r => r.Title));
        Assert.Equal("Recommended again", _shell.Toast?.Text);
        Assert.Equal("1", _shell.ExcludedCount);

        ServerHides(a, b);
        await _shell.UndoToastCommand.ExecuteAsync(null);
        await _api.Received(1).ExcludeTrack(a.Id, Arg.Any<CancellationToken>());
        Assert.Equal(["A", "B"], page.Rows.Select(r => r.Title));
    }

    [Fact]
    public async Task ThePageShowsTheEmptyAndFailedStates()
    {
        ServerHides();
        var empty = new HiddenTracksPageViewModel(_shell);
        await empty.EnsureLoaded();
        Assert.True(empty.IsEmpty);
        Assert.False(empty.HasRows);
        Assert.False(empty.LoadFailed);

        _api.ExcludedTracks(Arg.Any<CancellationToken>()).ThrowsAsync(Error(HttpStatusCode.InternalServerError));
        var failed = new HiddenTracksPageViewModel(_shell);
        await failed.EnsureLoaded();
        Assert.True(failed.LoadFailed);
        Assert.False(failed.IsEmpty);
        Assert.False(failed.HasRows);
    }

    [Fact]
    public async Task SigningOutForgetsTheHiddenTracks()
    {
        var t = Make.Track("A");
        ServerHides(t);
        await _shell.LoadExcludedTracks();
        _shell.SignOut();
        Assert.False(_shell.IsExcluded(t.Id));
        Assert.Equal("", _shell.ExcludedCount);
    }
}
