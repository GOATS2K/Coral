using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Like and Dislike (plan 323) drawn by the real views, in dark and light: an album track with no buttons, a More like
/// this pick with Dislike and Like in the player bar, liked, disliked, the row menu, its toasts, and the playlist page's
/// row menu. With CORAL_VIEW_OUT set, each frame is saved as a PNG.
/// </summary>
[Collection(nameof(Snapshots))]
public class TrackRatingViewTests
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task LikeAndDislikeDraw()
    {
        var app = Application.Current!;
        var before = app.RequestedThemeVariant;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Draw(theme == ThemeVariant.Dark ? "dark" : "light");
            }
        }
        finally
        {
            app.RequestedThemeVariant = before;
        }
    }

    private static async Task Draw(string theme)
    {
        var api = Make.Api();
        var album = Guid.NewGuid();
        var tracks = new[] { "Lil Souljah (feat. Slay)", "Zusterliefde", "Gimmie a Sec (feat. Danny Sanchez)", "Old Times' Sake" }
            .Select(t => Make.Track(t, album, "Lenzman")).ToList();
        var recs = new[] { "Northern Lights", "Paper Planes", "Slow Motion", "Late Train", "Blue Hour", "Cold Water" }
            .Select(t => Make.Track(t, artist: "Redeyes")).ToList();
        api.RecommendationsForTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(recs));
        var playlist = Guid.NewGuid();
        api.Playlist(playlist, Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = playlist, Name = "Late night rollers", Description = "", TrackCount = tracks.Count, DurationInSeconds = tracks.Sum(t => t.DurationInSeconds),
            Artworks = [], CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch,
            Tracks = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
        });
        api.RecommendationsForPlaylist(playlist, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(recs));

        var view = await ViewShell.Create(api, name: "rating-view");
        var shell = view.Shell;
        var window = view.Window();
        try
        {
            // An album track: no buttons.
            shell.Play(tracks, 2, new PlaybackContext(PlaybackContextKind.Album, album));
            shell.NowPlayingOpen = true;
            await Pump(() => shell.NowPlaying.MoreLikeThis.Count > 0);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.False(Buttons(window).IsEffectivelyVisible);
            Snap(window, $"rate-album-track-{theme}");

            // A More like this pick: Dislike then Like between the title and the ···.
            shell.Player.PlayRecommendation(recs[1], null);
            shell.NowPlaying.CanRate = true;
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.True(Buttons(window).IsEffectivelyVisible);
            Assert.Equal("Rate this track", AutomationProperties.GetName(Buttons(window)));
            Snap(window, $"rate-buttons-{theme}");

            shell.NowPlaying.LikeCommand.Execute(null);
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Equal("Selected", AutomationProperties.GetItemStatus(Named<Button>(window, "LikeButton")));
            Snap(window, $"rate-liked-{theme}");

            shell.NowPlaying.DislikeCommand.Execute(null);
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Snap(window, $"rate-disliked-{theme}");
            shell.NowPlaying.DislikeCommand.Execute(null);
            Assert.Null(shell.NowPlaying.Rating);

            // The More like this row's menu: Like and Dislike open the recommend group.
            var row = shell.NowPlaying.MoreLikeThis.First(r => r.Track.Id == recs[3].Id);
            var text = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == recs[3].Title && t.IsEffectivelyVisible);
            MenuHost.Show(text, shell.TrackMenu(row.Target), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Assert.NotNull(MenuItem(window, "Like"));
            Snap(window, $"rate-row-menu-{theme}");
            MenuItem(window, "Like").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            CloseMenus(window);
            await Pump(() => shell.Toast is not null);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal($"Coral will recommend more tracks like {recs[3].Title}", shell.Toast?.Line);
            Snap(window, $"rate-row-liked-toast-{theme}");

            // Reopened: Like is filled. Choosing it again removes the rating.
            shell.Toast = null;
            MenuHost.Show(text, shell.TrackMenu(row.Target), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Snap(window, $"rate-row-menu-liked-{theme}");
            MenuItem(window, "Like").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            CloseMenus(window);
            await Pump(() => shell.Toast?.Line == "Rating removed");
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Snap(window, $"rate-row-removed-toast-{theme}");

            await shell.RateRow(recs[4], TrackRatingValue.Down, row.Target.Rate!);
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Snap(window, $"rate-row-disliked-toast-{theme}");

            shell.RatingFailed();
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Snap(window, $"rate-failed-toast-{theme}");
            shell.Toast = null;

            // The playlist page's More like this: the same two items, rated for the playlist.
            shell.NowPlayingOpen = false;
            shell.OpenPlaylist(playlist, "Late night rollers");
            await Pump(() => shell.CurrentPage is PlaylistPageViewModel { IsLoading: false, RecommendationsLoaded: true });
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            var page = (PlaylistPageViewModel)shell.CurrentPage!;
            var pv = window.GetVisualDescendants().OfType<PlaylistView>().Single();
            window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.GetVisualDescendants().Contains(pv))?.ScrollToEnd();
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            var rec = page.MoreLikeThis[2];
            Assert.Equal(TrackRatingSource.PlaylistRecommendations, rec.Row.Target.Rate?.Source);
            var recText = window.GetVisualDescendants().OfType<TextBlock>().Last(t => t.Text == rec.Track.Title && t.IsEffectivelyVisible);
            MenuHost.Show(recText, shell.TrackMenu(rec.Row.Target), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Snap(window, $"rate-playlist-menu-{theme}");
            CloseMenus(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static StackPanel Buttons(Window w) => Named<StackPanel>(w, "RateButtons");

    private static T Named<T>(Window w, string name) where T : Control =>
        w.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static MenuItem MenuItem(Window w, string label) =>
        w.GetVisualDescendants().OfType<OverlayLayer>().SelectMany(l => l.GetVisualDescendants()).Concat(w.GetVisualDescendants())
            .OfType<MenuItem>().First(m => m.Header as string == label);

    private static void CloseMenus(Window w)
    {
        foreach (var layer in w.GetVisualDescendants().OfType<OverlayLayer>())
        foreach (var m in layer.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
        foreach (var m in w.GetVisualDescendants().OfType<ContextMenu>().ToList()) m.Close();
    }

    private static void Snap(Window window, string name)
    {
        if (string.IsNullOrEmpty(Out)) return;
        Directory.CreateDirectory(Out);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Save(Path.Combine(Out, name + ".png"));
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
