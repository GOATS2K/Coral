using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The Search page with a track as the Top result, dark and light, on the fake API. Saves PNGs to CORAL_VIEW_OUT; returns at once without it.</summary>
[Collection(nameof(Snapshots))]
public class TopResultViewTests
{
    [AvaloniaFact]
    public async Task ATrackTopResultDraws()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var api = Make.Api();
        var album = new SimpleAlbumDto { Id = Guid.NewGuid(), Name = "Blue Hours", Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false };
        var t = Make.Track("Night Drive", album.Id, "Mira Vale");
        var full = new TrackDto
        {
            Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Genres = [],
            Favorited = false, Format = t.Format, Album = album,
        };
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            TopResult = new SearchTopResult { Kind = SearchResultKind.Track, Track = full },
            Albums = [], Artists = [], Tracks = [full], TotalAlbums = 0, TotalArtists = 0, TotalTracks = 1,
        }));
        var ui = await ViewShell.Create(api, name: "top-view");
        var window = ui.Window();
        var app = Application.Current!;
        try
        {
            var page = new SearchPageViewModel(ui.Shell);
            ui.Shell.Navigate(page);
            page.Query = "night";
            await Pump(() => page.Top is not null && page.Tracks.Count > 0, TimeSpan.FromSeconds(10));
            Directory.CreateDirectory(dir);
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Pump(() => false, TimeSpan.FromMilliseconds(600));
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"top-track-{(theme == ThemeVariant.Light ? "light" : "dark")}.png"));
            }
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = ThemeVariant.Dark;
            Motion.Override = null;
        }
    }

    private static async Task Pump(Func<bool> until, TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
