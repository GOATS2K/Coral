using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

[Collection(nameof(Snapshots))]
public class AlbumsScrollTests
{
    [AvaloniaFact]
    public async Task BackFromAnAlbumReturnsToItsPlaceInTheGrid()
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

            ui.Shell.GoBackCommand.Execute(null);
            await ServerModeViewTests.Pump(() => Math.Abs(scroller.Offset.Y - place) < 1, TimeSpan.FromSeconds(10));
            Assert.InRange(scroller.Offset.Y, place - 1, place + 1);
        }
        finally { window.Close(); }
    }
}
