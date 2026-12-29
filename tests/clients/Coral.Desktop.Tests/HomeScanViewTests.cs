using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views.Controls;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The scan card on Home follows what the library hub tells.</summary>
[Collection(nameof(Snapshots))]
public class HomeScanViewTests
{
    private sealed class FakeLibraryHub : ILibraryHub
    {
        public ILibraryHubEvents Events { get; private set; } = null!;
        public Task Start(ILibraryHubEvents events, CancellationToken ct = default)
        {
            Events = events;
            return Task.CompletedTask;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static SimpleAlbumDto Album(string name) => new()
    {
        Id = Guid.NewGuid(), Name = name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
    };

    private static Task Until(Func<bool> done) => ServerModeViewTests.Pump(done, TimeSpan.FromSeconds(5));

    private static ICoralApi Api(List<SimpleAlbumDto> albums)
    {
        var api = Make.Api(); // not an admin
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(_ => albums.ToList());
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(_ => albums.ToList());
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RecentlyPlayedDto>>([]));
        return api;
    }

    [AvaloniaFact]
    public async Task TheCardFollowsAScanAndItsAlbumsShowAsTheyAreSaved()
    {
        var albums = new List<SimpleAlbumDto> { Album("First") };
        var ui = await ViewShell.Create(Api(albums), name: "home-scan");
        var now = DateTime.UtcNow;
        ui.Shell.Now = () => now;
        var hub = new FakeLibraryHub();
        await ui.Shell.ListenToLibrary(hub);
        var window = ui.Window();
        try
        {
            ui.Shell.GoHomeCommand.Execute(null);
            var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
            await Until(() => home.Sections.Count > 0 && window.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "ScanCard"));
            var card = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ScanCard");
            var line = card.GetVisualDescendants().OfType<TextBlock>().Single();
            var ring = card.GetVisualDescendants().OfType<ProgressRing>().Single();
            Assert.False(card.IsVisible);

            var scan = new ScanProgress(Guid.NewGuid());
            hub.Events.ScanMoved(scan);
            await Until(() => card.IsVisible);
            Assert.True(card.IsVisible);
            Assert.Equal("Scanning", line.Text);
            Assert.Equal(0, ring.Value);

            scan = scan with { Counted = true, ExpectedTracks = 8300, TracksAdded = 3000, TracksUpdated = 240 };
            hub.Events.ScanMoved(scan);
            await Until(() => line.Text != "Scanning");
            Assert.Equal($"Scanning · {3240:N0} of {8300:N0} tracks", line.Text);
            Assert.Equal(3240 / 8300.0, ring.Value, 6);

            // A saved batch: its album comes in place.
            var section = home.Sections[0];
            var first = section.Cards[0];
            albums.Add(Album("From the batch"));
            now += TimeSpan.FromSeconds(4);
            hub.Events.ScanMoved(scan with { BatchesSaved = 1 });
            await Until(() => home.Sections[0].Cards.Count == 2);
            Assert.Equal(["First", "From the batch"], home.Sections[0].Cards.Select(c => c.Title));
            Assert.False(home.IsLoading);

            // All tracks are in, the analysis goes on: the card goes, and stays away.
            scan = scan with { IndexingDone = true, TracksAdded = 8060 };
            hub.Events.ScanMoved(scan);
            await Until(() => !card.IsVisible);
            Assert.False(card.IsVisible);
            hub.Events.ScanMoved(scan);
            await ServerModeViewTests.Pump(() => card.IsVisible, TimeSpan.FromMilliseconds(200));
            Assert.False(card.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public async Task FoldersAreAddedUpAndTheCardStaysBetweenThem()
    {
        var scans = new LibraryScans { Linger = TimeSpan.FromMilliseconds(100) };
        var lines = new List<string?>();
        scans.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LibraryScans.Line)) lines.Add(scans.Line); };
        var one = new ScanProgress(Guid.NewGuid(), Counted: true, ExpectedTracks: 10, TracksAdded: 10);
        var two = new ScanProgress(Guid.NewGuid());

        scans.Moved(one);
        scans.Moved(one with { IndexingDone = true });
        scans.Moved(two);
        scans.Moved(two with { Counted = true, ExpectedTracks = 30, TracksAdded = 5 });
        Assert.Equal("Scanning · 15 of 40 tracks", scans.Line);
        Assert.Equal(15 / 40.0, scans.Fraction, 6);
        Assert.DoesNotContain(null, lines);

        scans.Ended(two.RequestId);
        for (var i = 0; i < 100 && scans.Line is not null; i++) await Task.Delay(50);
        Assert.Null(scans.Line);
    }

    [Fact]
    public void TheFileWatcherAndAScanWithNothingNewShowNoCard()
    {
        var scans = new LibraryScans();
        scans.Moved(new ScanProgress(Guid.NewGuid(), Counted: true, FromFileWatcher: true, ExpectedTracks: 3, TracksUpdated: 1));
        scans.Moved(new ScanProgress(Guid.NewGuid(), Counted: true));
        Assert.Null(scans.Line);
    }

    [Fact]
    public void ConnectingAgainShowsOnlyTheScansThatStillRun()
    {
        var scans = new LibraryScans();
        var gone = new ScanProgress(Guid.NewGuid(), Counted: true, ExpectedTracks: 10, TracksAdded: 1);
        scans.Moved(gone);
        scans.Running([new ScanProgress(Guid.NewGuid(), Counted: true, ExpectedTracks: 20, TracksAdded: 2)]);
        Assert.Equal("Scanning · 2 of 20 tracks", scans.Line);
    }
}
