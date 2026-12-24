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
