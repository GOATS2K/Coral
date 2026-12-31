using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// Show in Explorer: only when the music is on this computer (the built-in server is in Coral.Desktop.EmbeddedTests),
/// and a missing file or a refused request shows a toast and never opens a window.
/// </summary>
[Collection(nameof(ShowInExplorerTests))]
[CollectionDefinition(nameof(ShowInExplorerTests), DisableParallelization = true)]
public class ShowInExplorerTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api;
    private readonly List<string> _shown = [];
    private bool _opens = true;
    private static string Label => FileReveal.MenuLabel;

    public ShowInExplorerTests()
    {
        _api = Make.Api(admin: true);
        // A Coral server on this computer.
        _api.Base.Returns(new Uri("http://127.0.0.1:5036/"));
        var player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-reveal-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
            IsAdmin = true,
        };
        FileReveal.Override = path =>
        {
            _shown.Add(path);
            return _opens;
        };
    }

    public void Dispose() => FileReveal.Override = null;

    private static IReadOnlyList<string> Labels(IReadOnlyList<MenuEntry> menu) => menu.Select(m => m.IsSeparator ? "—" : m.Label).ToList();

    private static AlbumTarget Album(Guid id) => new(id, "Album", [], null);

    private static string RealFile(string name)
    {
        var file = Path.Combine(TestTemp.Dir("coral-reveal").FullName, Guid.NewGuid().ToString("N"), name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        return file;
    }

    [Fact]
    public void TheLabelFollowsTheSystem() =>
        Assert.Equal(OperatingSystem.IsWindows() ? "Show in Explorer" : OperatingSystem.IsMacOS() ? "Show in Finder" : "Show in folder", Label);

    [Fact]
    public void EveryTrackMenuAndTheAlbumMenuHaveIt()
    {
        var t = Make.Track("A");
        Assert.Equal(["Play next", "Add to queue", "Start radio", "Add to playlist", "Convert", "Add to favourites", "—", "Go to album", "Go to artist", "—", "Track details", Label, "Edit tags", "Analyse again", "—", "Don’t recommend this track"],
            Labels(_shell.TrackMenu(new TrackTarget(t))));
        Assert.Contains(Label, Labels(_shell.TrackMenu(new TrackTarget(t, QueueId: Guid.NewGuid()))));
        Assert.Contains(Label, Labels(_shell.TrackMenu(new TrackTarget(t, PlaylistId: Guid.NewGuid(), PlaylistTrackId: Guid.NewGuid()))));
        var bar = Labels(_shell.PlayerBarMenu(t)).ToList();
        Assert.Equal(bar.IndexOf("Track details") + 1, bar.IndexOf(Label));
        Assert.Equal(["Play next", "Add to queue", "Add to playlist", "Convert", .. OperatingSystem.IsWindows() ? ["Burn to CD…"] : Array.Empty<string>(), "Add to favourites", "—", Label, "Edit tags", "Analyse again"],
            Labels(_shell.AlbumMenu(Album(Guid.NewGuid()))));
    }

    [Fact]
    public void AServerOnAnotherComputerHasNoItem()
    {
        _api.Base.Returns(new Uri("http://203.0.113.5:5036/"));
        _shell.Api = null;
        _shell.Api = _api;
        Assert.False(_shell.CanShowFiles);
        Assert.DoesNotContain(Label, Labels(_shell.TrackMenu(new TrackTarget(Make.Track("A")))));
        Assert.DoesNotContain(Label, Labels(_shell.PlayerBarMenu(Make.Track("A"))));
        Assert.DoesNotContain(Label, Labels(_shell.AlbumMenu(Album(Guid.NewGuid()))));
    }

    [Fact]
    public void AUserWhoIsntAnAdminHasNoItemOnAStandaloneServer()
    {
        _shell.IsAdmin = false;
        Assert.False(_shell.CanShowFiles);
        Assert.DoesNotContain(Label, Labels(_shell.TrackMenu(new TrackTarget(Make.Track("A")))));
        Assert.DoesNotContain(Label, Labels(_shell.AlbumMenu(Album(Guid.NewGuid()))));
    }

    [Fact]
    public void OfflineHasNoItem()
    {
        _shell.Offline = true;
        Assert.DoesNotContain(Label, Labels(_shell.TrackMenu(new TrackTarget(Make.Track("A")))));
    }

    [Fact]
    public async Task TheItemShowsTheFile()
    {
        var t = Make.Track("A");
        var file = RealFile("01 A.flac");
        _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).Returns(new TrackFileDto { Path = file });
        _shell.TrackMenu(new TrackTarget(t)).Single(m => m.Label == Label).Pick!();
        await Until(() => _shown.Count == 1);
        Assert.Equal([file], _shown);
        Assert.Null(_shell.Toast);
    }

    [Fact]
    public async Task AMissingFileShowsAToastAndNoWindow()
    {
        var t = Make.Track("A");
        _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).Returns(new TrackFileDto { Path = Path.Combine(TestTemp.Root, "gone", "01 A.flac") });
        await _shell.ShowTrackFile(t.Id, null);
        Assert.Empty(_shown);
        Assert.Equal("Can’t find this file.", _shell.Toast?.Text);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ARefusedRequestShowsTheSameToast(HttpStatusCode status)
    {
        var t = Make.Track("A");
        _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "no" }, status));
        await _shell.ShowTrackFile(t.Id, null);
        Assert.Empty(_shown);
        Assert.Equal("Can’t find this file.", _shell.Toast?.Text);
        Assert.False(_shell.Offline);
    }

    [Fact]
    public async Task AnUnreachableServerGoesOffline()
    {
        var t = Make.Track("A");
        _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).ThrowsAsync(CoralApiException.UnreachableServer(new HttpRequestException("down")));
        await _shell.ShowTrackFile(t.Id, null);
        Assert.Empty(_shown);
        Assert.True(_shell.Offline);
    }

    [Fact]
    public async Task AFileManagerThatFailsShowsCantOpen()
    {
        var t = Make.Track("A");
        _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).Returns(new TrackFileDto { Path = RealFile("01 A.flac") });
        _opens = false;
        await _shell.ShowTrackFile(t.Id, null);
        Assert.Equal("Can’t open the folder.", _shell.Toast?.Text);
    }

    [Fact]
    public async Task ASlowRevealRunsOnItsOwnThreadAndASecondClickWaitsForIt()
    {
        var t = Make.Track("A");
        _api.TrackFile(t.Id, Arg.Any<CancellationToken>()).Returns(new TrackFileDto { Path = RealFile("01 A.flac") });
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Thread? revealThread = null;
        var calls = 0;
        FileReveal.Override = _ =>
        {
            revealThread = Thread.CurrentThread;
            Interlocked.Increment(ref calls);
            started.Set();
            // Explorer takes seconds to return.
            release.Wait(TimeSpan.FromSeconds(30));
            return true;
        };

        var caller = Thread.CurrentThread;
        var first = _shell.ShowTrackFile(t.Id, null);
        Assert.True(await Task.Run(() => started.Wait(TimeSpan.FromSeconds(10))));
        Assert.False(first.IsCompleted);
        Assert.NotSame(caller, revealThread);
        Assert.False(revealThread!.IsThreadPoolThread);
        if (OperatingSystem.IsWindows()) Assert.Equal(ApartmentState.STA, revealThread.GetApartmentState());

        // A second click while the first is under way: it returns and starts no other reveal.
        await _shell.ShowTrackFile(t.Id, null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, calls);
        Assert.False(first.IsCompleted);

        release.Set();
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(_shell.Toast);

        // Once it's done, the next click reveals again.
        await _shell.ShowTrackFile(t.Id, null);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task TheShellThreadGivesTheResultAndTheError()
    {
        Assert.Equal(42, await FileReveal.OnShellThread(() => 42));
        await Assert.ThrowsAsync<InvalidOperationException>(() => FileReveal.OnShellThread<int>(() => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task AnAlbumShowsItsFirstTrackInAlbumOrder()
    {
        var id = Guid.NewGuid();
        var second = Make.Track("Two", id) with { TrackNumber = 2 };
        var first = Make.Track("One", id) with { TrackNumber = 1 };
        var other = Make.Track("Disc two", id) with { DiscNumber = 2, TrackNumber = 1 };
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = id, Name = "A", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [], Artists = [],
            Tracks = [other, second, first],
        });
        var file = RealFile("01 One.flac");
        _api.TrackFile(first.Id, Arg.Any<CancellationToken>()).Returns(new TrackFileDto { Path = file });
        await _shell.ShowAlbumFile(id, null);
        Assert.Equal([file], _shown);
    }

    [Fact]
    public async Task AnEmptyAlbumShowsTheToast()
    {
        var id = Guid.NewGuid();
        _api.Album(id, Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "no" }, HttpStatusCode.NotFound));
        await _shell.ShowAlbumFile(id, null);
        Assert.Empty(_shown);
        Assert.Equal("Can’t find this file.", _shell.Toast?.Text);
    }

    // The URI is made from the path's text alone, so these use Linux paths on every system, and no files.
    [Theory]
    [InlineData("01 Track with spaces.flac")]
    [InlineData("02 Comma, and \"quotes\".flac")]
    [InlineData("03 #hash %25 ?query.flac")]
    [InlineData("04 春よ、来い.flac")]
    [InlineData("05 Björk Café.flac")]
    public void TheLinuxUriKeepsEveryName(string name)
    {
        var file = "/home/me/Music/" + name;
        var uri = FileReveal.FileUri(file);
        Assert.StartsWith("file:///", uri);
        Assert.DoesNotContain(' ', uri);
        Assert.DoesNotContain('#', uri);
        Assert.Equal(file, Uri.UnescapeDataString(uri["file://".Length..]));
    }

    [Fact]
    public void TheLinuxUriKeepsAVeryLongPath()
    {
        var folder = "/home/me/Music";
        for (var i = 0; i < 4; i++) folder += "/" + new string((char)('a' + i), 80) + " folder";
        var file = folder + "/01 Long, long track.flac";
        Assert.True(file.Length > 300);
        Assert.Equal(file, Uri.UnescapeDataString(FileReveal.FileUri(file)["file://".Length..]));
    }

    private static async Task Until(Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < end) await Task.Delay(20);
    }
}
