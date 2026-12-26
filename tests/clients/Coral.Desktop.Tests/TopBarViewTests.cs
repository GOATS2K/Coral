using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The top bar turns solid over the artist page's pill bar, and clear again on the next page.</summary>
[Collection(nameof(Snapshots))]
public class TopBarViewTests
{
    [AvaloniaFact]
    public async Task LeavingAScrolledArtistPage_ClearsTheTopBar()
    {
        var artist = new SimpleArtistDto { Id = Guid.NewGuid(), Name = "Artist", Favorited = false };
        SimpleAlbumDto Release(int n) => new()
        {
            Id = Guid.NewGuid(), Name = $"Release {n}", Artists = [artist], Type = n % 2 == 0 ? AlbumType.Album : AlbumType.EP, TrackCount = 10,
            ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
        };
        var releases = Enumerable.Range(1, 8).Select(Release).ToList();
        var api = Make.Api();
        api.Artist(artist.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = artist.Id, Name = artist.Name, Favorited = false, Releases = releases, FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        api.Album(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(ci => new AlbumDto
        {
            Id = ci.Arg<Guid>(), Name = "Release", ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Genres = [], Artists = [artist],
            Tracks = Enumerable.Range(1, 10).Select(i => Make.Track($"Track {i}", ci.Arg<Guid>()) with { TrackNumber = i }).ToList(),
        });
        api.RecommendationsForAlbum(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        var ui = await ViewShell.Create(api, name: "top-bar");
        var window = ui.Window();
        try
        {
            var bar = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "TopBar");
            var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
            ui.Shell.OpenArtist(artist.Id, artist.Name);
            await Settle(() => scroller.Extent.Height > 3000);
            scroller.Offset = new Vector(0, 1200);
            await Settle(() => window.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "PillBar" && b.IsVisible));
            Assert.NotEqual(Brushes.Transparent, bar.Background);

            ui.Shell.OpenAlbum(releases[0].Id);
            await Settle(() => window.GetVisualDescendants().OfType<AlbumView>().Any());
            await Settle();

            Assert.Equal(0, scroller.Offset.Y);
            Assert.Equal(Brushes.Transparent, bar.Background);
        }
        finally
        {
            window.Close();
        }
    }

    private static Task Settle(Func<bool>? until = null) => ServerModeViewTests.Pump(until ?? (() => false), TimeSpan.FromMilliseconds(until is null ? 300 : 5000));
}
