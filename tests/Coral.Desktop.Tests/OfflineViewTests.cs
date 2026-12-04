using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>W7 offline album page, rendered: Play and Shuffle follow whether anything is on this computer.</summary>
[Collection(nameof(Snapshots))]
public class OfflineViewTests
{
    [AvaloniaFact]
    public async Task PlayStaysEnabledOfflineWhenTracksAreDownloaded()
    {
        var root = Path.Combine(Path.GetTempPath(), "coral-offline-view", Guid.NewGuid().ToString("N"));
        var api = Make.Api();
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root, new FakeFiles());
        var shell = new ShellViewModel(new Player(new FakeEngine(), () => api), new SessionStore(Path.Combine(root, "s")), null,
            new PreferencesStore(Path.Combine(root, "p")), store) { Api = api };
        var id = Guid.NewGuid();
        var t = Make.Track("A", id);
        api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false, Tracks = [t], Genres = [],
        }));
        api.Sync(DownloadScope.Album, id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Album, ScopeId = id, Delivery = "original",
            Quality = "original", Status = SyncJobStatus.Ready,
            Tracks = [new DownloadTrackDto
            {
                Track = new TrackDto
                {
                    Id = t.Id, Title = t.Title, DurationInSeconds = 1, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Genres = [],
                    Favorited = false, Format = t.Format,
                    Album = new SimpleAlbumDto { Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false },
                },
                SearchText = "A", Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = 4, Link = "http://x/a",
            }],
        }));
        store.Download(new DownloadItem(DownloadScope.Album, id, "Album", "Album", [id], "original", null, [new DownloadEntry(t)], DateTimeOffset.Now));
        for (var i = 0; i < 200 && store.State(DownloadScope.Album, id) != DownloadState.Downloaded; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        // Offline before the page opens (and the view binds before its tracks load).
        shell.Offline = true;
        var page = new AlbumPageViewModel(shell, id);
        var window = new Window { Width = 1200, Height = 800, Content = new AlbumView { DataContext = page } };
        window.Show();
        await page.EnsureLoaded();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var pills = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("pill")).ToList();
        Assert.Equal(2, pills.Count);
        Assert.All(pills, b => Assert.Equal(1.0, b.Opacity));
        window.Close();
    }

    [AvaloniaFact]
    public async Task AnOpenPageGoesOfflineAndComesBackInPlace()
    {
        var root = Path.Combine(Path.GetTempPath(), "coral-offline-view", Guid.NewGuid().ToString("N"));
        var api = Make.Api();
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root, new FakeFiles());
        var shell = new ShellViewModel(new Player(new FakeEngine(), () => api), new SessionStore(Path.Combine(root, "s")), null,
            new PreferencesStore(Path.Combine(root, "p")), store) { Api = api };
        var id = Guid.NewGuid();
        api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false,
            Tracks = [Make.Track("A", id), Make.Track("B", id)], Genres = [],
        }));
        var page = new AlbumPageViewModel(shell, id);
        var window = new Window { Width = 1200, Height = 800, Content = new AlbumView { DataContext = page } };
        window.Show();
        await page.EnsureLoaded();
        Dispatcher.UIThread.RunJobs();

        var details = window.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Text == page.Details);
        var pills = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("pill")).ToList();
        var rows = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr")).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("2021 · 2 tracks · 7 min", details.Text);

        shell.Offline = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("2021 · 0 of 2 tracks downloaded", details.Text);
        // Greyed at .4 but still clickable: a click says nothing here is downloaded (shared offline rulings).
        Assert.All(pills, b => Assert.Equal(0.4, b.Opacity));
        Assert.All(rows, r => Assert.Equal(0.4, r.Opacity));

        shell.Offline = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("2021 · 2 tracks · 7 min", details.Text);
        Assert.All(pills, b => Assert.Equal(1.0, b.Opacity));
        Assert.All(rows, r => Assert.Equal(1.0, r.Opacity));
        window.Close();
    }
}
