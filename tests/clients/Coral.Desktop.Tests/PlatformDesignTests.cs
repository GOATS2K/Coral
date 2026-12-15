using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using NSubstitute;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;

namespace Coral.Desktop.Tests;

/// <summary>The desktop values that follow the platform or the window (#230).</summary>
[Collection(nameof(Snapshots))]
public class PlatformDesignTests
{
    [Theory]
    [InlineData(1200, 6)] // 1440 wide
    [InlineData(840, 4)]  // 1440 with Up next open
    [InlineData(784, 4)]  // the 1024 minimum
    [InlineData(1680, 9)] // 1920 wide
    public void CardColumnsFillTheContentWidth(double width, int columns) => Assert.Equal(columns, ShellViewModel.Columns(width));

    [AvaloniaFact]
    public void DialogButtonsPutThePrimaryFirstOnWindowsOnly()
    {
        try
        {
            foreach (var windows in new[] { false, true })
            {
                Chrome.ForceWindows = windows;
                var row = new DialogButtons();
                row.Children.Add(new Button { Content = "Cancel" });
                row.Children.Add(new Button { Content = "Save" });
                var window = new Window { Content = row };
                window.Show();
                window.Close();
                var order = row.Children.Select(c => ((Button)c).Content as string).ToList();
                Assert.Equal(windows || OperatingSystem.IsWindows() ? ["Save", "Cancel"] : new[] { "Cancel", "Save" }, order);
            }
        }
        finally
        {
            Chrome.ForceWindows = false;
        }
    }

    [AvaloniaFact]
    public async Task DiscographySectionsAre32ApartInGridAndList()
    {
        SimpleAlbumDto Album(string name, AlbumType type) => new()
        {
            Id = Guid.NewGuid(), Name = name, ReleaseYear = 2020, Type = type, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
            Artists = [new SimpleArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false }],
        };
        var artist = new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "X", Favorited = false,
            Releases = [Album("LP", AlbumType.Album), Album("EP", AlbumType.EP)], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        };
        var api = Make.Api();
        api.Artist(artist.Id, Arg.Any<CancellationToken>()).Returns(artist);
        var view = await ViewShell.Create(api, name: "disc-gap");
        var window = view.Window();
        try
        {
            var page = new DiscographyPageViewModel(view.Shell, artist.Id, "X");
            view.Shell.Navigate(page);
            await page.EnsureLoaded();
            foreach (var list in new[] { false, true })
            {
                page.ListView = list;
                for (var i = 0; i < 10; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); await Task.Delay(20); }
                var headings = window.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.Classes.Contains("h2") && t.IsEffectivelyVisible && t.FindAncestorOfType<DiscographyView>() is not null).ToList();
                Assert.Equal(2, headings.Count);
                // The first section's last card text (grid) or last row (list) ends 32 above the second heading.
                var first = (StackPanel)headings[0].Parent!;
                var last = first.Children.Last(c => c.IsVisible);
                IEnumerable<Control> ends = list ? last.GetVisualDescendants().OfType<ListRowView>() : last.GetVisualDescendants().OfType<TextBlock>();
                var content = ends
                    .Where(c => c.IsEffectivelyVisible && c.Bounds.Height > 0)
                    .Max(c => c.TranslatePoint(new Point(0, c.Bounds.Height), window)!.Value.Y);
                var top = headings[1].TranslatePoint(default, window)!.Value.Y;
                Assert.Equal(32, top - content, 1);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SearchFollowsTheColumnsWithNoNewSearch()
    {
        var albums = Enumerable.Range(0, 8).Select(i => new SimpleAlbumDto
        {
            Id = Guid.NewGuid(), Name = $"A{i}", Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
        }).ToList();
        var api = Make.Api();
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            Artists = [], Albums = albums, Tracks = [], TotalArtists = 0, TotalAlbums = albums.Count, TotalTracks = 0,
        }));
        var view = await ViewShell.Create(api, name: "search-columns");
        var search = new SearchPageViewModel(view.Shell);
        view.Shell.Navigate(search);
        search.Query = "a";
        for (var i = 0; i < 500 && search.Albums.Count == 0; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
        view.Shell.ContentWidth = 1200;
        Assert.Equal(6, search.ShownAlbums.Count());
        Assert.True(search.MoreAlbums);

        var changed = new List<string?>();
        search.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        view.Shell.ContentWidth = 1680; // 9 columns
        view.Shell.ContentWidth = 784;  // 4 columns
        await Task.Delay(400);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(4, search.ShownAlbums.Count());
        Assert.Contains(nameof(SearchPageViewModel.ShownAlbums), changed);
        Assert.Equal(8, search.Albums.Count);
        await api.Received(1).Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }
}
