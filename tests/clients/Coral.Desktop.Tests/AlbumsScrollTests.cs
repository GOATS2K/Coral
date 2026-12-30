using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

[Collection(nameof(Snapshots))]
public class AlbumsScrollTests
{
    [AvaloniaFact]
    public async Task BackFromAnAlbumReturnsDirectlyToItsPlaceInTheGrid()
    {
        var api = Make.Api();
        var albums = Enumerable.Range(0, 120).Select(i => new SimpleAlbumDto
        {
            Id = Guid.NewGuid(), Name = $"Album {i:D3}", Artists = [], ReleaseYear = 2021,
            CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(-i), Favorited = false,
        }).ToList();
        var chosen = albums[^1];
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(albums);
        api.Album(chosen.Id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = chosen.Id, Name = chosen.Name, Artists = [], ReleaseYear = 2021,
            CreatedAt = chosen.CreatedAt, Favorited = false, Tracks = [], Genres = [],
        });

        var ui = await ViewShell.Create(api, name: "albums-scroll");
        var window = ui.Window();
        try
        {
            ui.Shell.GoAlbumsCommand.Execute(null);
            var page = Assert.IsType<AlbumsPageViewModel>(ui.Shell.CurrentPage);
            await ServerModeViewTests.Pump(() => page.Cards.Count == albums.Count, TimeSpan.FromSeconds(10));

            var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
            await ServerModeViewTests.Pump(() => scroller.Extent.Height > 1500, TimeSpan.FromSeconds(10));
            scroller.Offset = new Vector(0, scroller.Extent.Height);
            await ServerModeViewTests.Pump(() => scroller.Offset.Y > 1000, TimeSpan.FromSeconds(10));
            var place = scroller.Offset.Y;

            ui.Shell.OpenAlbum(chosen.Id);
            await ServerModeViewTests.Pump(() => scroller.Offset.Y == 0, TimeSpan.FromSeconds(10));

            double? atFirstRender = null;
            IReadOnlyList<int>? shownAtFirstRender = null;
            ui.Shell.GoBackCommand.Execute(null);
            Dispatcher.UIThread.Post(() =>
            {
                atFirstRender = scroller.Offset.Y;
                shownAtFirstRender = window.GetVisualDescendants().OfType<CardGrid>().FirstOrDefault()?.ShownCards;
            }, DispatcherPriority.Render);
            await ServerModeViewTests.Pump(() => atFirstRender is not null, TimeSpan.FromSeconds(10));
            Assert.InRange(atFirstRender!.Value, place - 1, place + 1);
            Assert.NotNull(shownAtFirstRender);
            Assert.Contains(albums.Count - 1, shownAtFirstRender);
            Assert.DoesNotContain(0, shownAtFirstRender);

            // Rapid forward/back settles at the saved place and keeps recording subsequent scrolls.
            ui.Shell.GoForwardCommand.Execute(null);
            ui.Shell.GoBackCommand.Execute(null);
            await ServerModeViewTests.Pump(() => Math.Abs(scroller.Offset.Y - place) < 1, TimeSpan.FromSeconds(10));
            scroller.Offset = new Vector(0, 400);
            await ServerModeViewTests.Pump(() => Math.Abs(page.ScrollY - 400) < 1, TimeSpan.FromSeconds(10));
            Assert.InRange(page.ScrollY, 399, 401);
        }
        finally { window.Close(); }
    }
}
