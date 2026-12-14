using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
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

/// <summary>W20 drawn by the real view: the header, 10 rows with their + circles, Show more; + turns into the ✓.</summary>
[Collection(nameof(Snapshots))]
public class PlaylistMoreLikeThisViewTests
{
    [AvaloniaFact]
    public async Task ThePlaylistPageDrawsMoreLikeThis()
    {
        var api = Make.Api();
        var id = Guid.NewGuid();
        var tracks = Enumerable.Range(1, 4).Select(i => Make.Track($"In {i}")).ToList();
        PlaylistDto Playlist(IReadOnlyList<SimpleTrackDto> list) => new()
        {
            Id = id, Name = "Late night rollers", Description = "", TrackCount = list.Count, DurationInSeconds = list.Sum(t => t.DurationInSeconds),
            Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = list.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
        };
        var recs = Enumerable.Range(1, 14).Select(i => Make.Track($"Like {i}", artist: "Redeyes")).ToList();
        api.Playlist(id, Arg.Any<CancellationToken>()).Returns(Playlist(tracks));
        api.RecommendationsForPlaylist(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(recs));
        api.AddToPlaylist(id, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(Playlist([.. tracks, recs[1]]));
        api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>([]));
        api.Me(Arg.Any<CancellationToken>()).Returns<Task<UserDto>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));

        var player = new Player(new FakeEngine(), () => api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-playlist-recs-view", Guid.NewGuid().ToString("N"))), new Coral.Desktop.Theme.Lighting(Application.Current!)) { Api = api };
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            shell.OpenPlaylist(id, "Late night rollers");
            await Pump(() => shell.CurrentPage is PlaylistPageViewModel { IsLoading: false, RecommendationsLoaded: true });
            var view = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "More like this" && t.IsEffectivelyVisible);
            var adds = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("addRec")).ToList();
            Assert.Equal(10, adds.Count);
            Assert.Equal($"Add {recs[0].Title} to this playlist", AutomationProperties.GetName(adds[0]));
            Assert.Contains(view.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Show more" && b.IsEffectivelyVisible);
            Assert.Contains(view.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "New recommendations");

            adds[1].Command!.Execute(null);
            await Pump(() => adds[1].Classes.Contains("added"));
            Assert.Equal($"{recs[1].Title} added", AutomationProperties.GetName(adds[1]));

            if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            {
                window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.GetVisualDescendants().Contains(view))?.ScrollToEnd();
                await Pump(() => false, TimeSpan.FromMilliseconds(500));
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, "playlist-more-like-this.png"));
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task Pump(Func<bool> until, TimeSpan? max = null)
    {
        var end = DateTime.UtcNow + (max ?? TimeSpan.FromSeconds(10));
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
