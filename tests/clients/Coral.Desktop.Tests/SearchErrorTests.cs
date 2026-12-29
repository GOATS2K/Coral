using Avalonia.Headless.XUnit;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>A search that fails says so on the page, and the next one that works takes the message away.</summary>
[Collection(nameof(Snapshots))]
public class SearchErrorTests
{
    [AvaloniaFact]
    public async Task OpeningSearchWithoutAServerShowsTheError()
    {
        var api = Make.Api();
        Fail(api);
        var ui = await ViewShell.Create(api);
        var page = new SearchPageViewModel(ui.Shell) { Query = "high contrast" };

        await page.EnsureLoaded();

        Assert.Equal("Couldn’t reach the server.", page.Error);
        Assert.False(page.ShowContent);
    }

    [AvaloniaFact]
    public async Task TheNextSearchThatWorksClearsTheError()
    {
        var api = Make.Api();
        var ui = await ViewShell.Create(api);
        var page = new SearchPageViewModel(ui.Shell);
        await page.EnsureLoaded();

        Fail(api);
        page.Query = "high";
        await Until(() => page.Error is not null);
        Assert.Equal("Couldn’t reach the server.", page.Error);

        api.Search(default!, default, default, default).ReturnsForAnyArgs(new SearchResult { Artists = [], Albums = [], Tracks = [], TotalArtists = 0, TotalAlbums = 0, TotalTracks = 0 });
        page.Query = "high contrast";
        await Until(() => page.NoResults is not null);
        Assert.Null(page.Error);
        Assert.True(page.ShowContent);
    }

    private static void Fail(ICoralApi api) =>
        api.Search(default!, default, default, default).ThrowsAsyncForAnyArgs(CoralApiException.UnreachableServer(new HttpRequestException("Connection refused")));

    private static Task Until(Func<bool> done) => ServerModeViewTests.Pump(done, TimeSpan.FromSeconds(5));
}
