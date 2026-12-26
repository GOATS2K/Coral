using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Things that line up: the key and BPM of a long track with those of the other rows, and the artist links in a release's
/// line with the text around them. With CORAL_VIEW_OUT set, each frame is saved.
/// </summary>
[Collection(nameof(Snapshots))]
public class RowAlignmentViewTests
{
    [AvaloniaFact]
    public async Task ALongTrackKeepsItsKeyAndBpmInLine()
    {
        var id = Guid.NewGuid();
        var key = new TrackKeyDto { Camelot = "4A", Name = "F minor", Source = MusicalKeySource.Tag };
        var api = Make.Api();
        api.Album(id, Arg.Any<CancellationToken>()).Returns(Album(id, [],
        [
            Make.Track("Continuous DJ Mix", id, seconds: 3868) with { Key = key },
            Make.Track("Let You Know", id, seconds: 270) with { TrackNumber = 2, Key = key, Bpm = 174, BpmSource = BpmSource.Tag },
            Make.Track("Without You", id, seconds: 728) with { TrackNumber = 3, Key = key, Bpm = 172, BpmSource = BpmSource.Tag },
        ]));
        var view = await ViewShell.Create(api, name: "row-alignment");
        view.Shell.TrackInfo.ShowKey = view.Shell.TrackInfo.ShowBpm = true;
        var window = view.Window();
        try
        {
            view.Shell.OpenAlbum(id);
            await Pump(() => window.GetVisualDescendants().OfType<TrackCells>().Count() == 3);
            Save(window, "long-track");

            var lefts = window.GetVisualDescendants().OfType<TrackCells>().Select(c => c.TranslatePoint(default, window)!.Value.X).ToList();
            Assert.Equal(3, lefts.Count);
            Assert.All(lefts, x => Assert.Equal(lefts[0], x, 0.5));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ArtistLinksInAReleasesLine_SitOnTheTextsBaseline()
    {
        var page = Artist("DJ Zinc");
        var release = new SimpleAlbumDto
        {
            Id = Guid.NewGuid(), Name = "Friends", ReleaseYear = 2018, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
            Artists = [page, Artist("DJ Marky"), Artist("Camo & Krooked"), Artist("Perspective Shift")],
        };
        var api = Make.Api();
        var view = await ViewShell.Create(api, name: "release-line");
        var model = new ReleaseTracksViewModel(view.Shell, release, page.Id,
            album: id => Task.FromResult(Album(id, [page], [Make.Track("One", id, page.Name)])));
        var window = new Window { Width = 800, Height = 300, Content = new ReleaseTracksView { DataContext = model } };
        window.Show();
        try
        {
            await Pump(() => window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("lineLink")) == 3);
            Save(window, "release-line");

            var line = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("line"));
            var names = line.GetVisualDescendants().OfType<TextBlock>().ToList();
            Assert.Equal(["DJ Marky", "Camo & Krooked", "Perspective Shift"], names.Select(n => n.Text));
            Assert.All(names, n => Assert.Equal(line.TextLayout.Baseline, n.TranslatePoint(new Point(0, n.TextLayout.Baseline), line)!.Value.Y, 0.5));
            Assert.Equal(18, line.Bounds.Height, 0.5);
        }
        finally
        {
            window.Close();
        }
    }

    private static SimpleArtistDto Artist(string name) => new() { Id = Guid.NewGuid(), Name = name, Favorited = false };

    private static AlbumDto Album(Guid id, List<SimpleArtistDto> artists, List<SimpleTrackDto> tracks) => new()
    {
        Id = id, Name = "NQ State Of Mind, Vol. 4", ReleaseYear = 2024, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [],
        Artists = artists, Tracks = tracks,
    };

    private static void Save(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }

    /// <summary>Draws until it is so, and a few frames more for the layout.</summary>
    private static async Task Pump(Func<bool> until)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        for (var after = 0; after < 5 && DateTime.UtcNow < end; after = until() ? after + 1 : 0)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(20);
        }
    }
}
