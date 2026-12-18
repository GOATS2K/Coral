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
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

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
        if (RealServer.Url is null) return;
        Motion.Override = true;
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
            Motion.Override = null;
        }
    }

    /// <summary>
    /// A track from the coral server whose album has a cover and whose first 10 More like this tracks all have covers,
    /// so every row, toast and the player bar show real artwork. Of those, the one whose list holds the longest title:
    /// that track (<c>Pick</c>) plays from More like this, to show a long title beside Like and Dislike.
    /// </summary>
    private static async Task<(SimpleTrackDto Seed, IReadOnlyList<SimpleTrackDto> Recs, SimpleTrackDto Pick)> PickSeed(ICoralApi api)
    {
        var withArt = (await api.AllAlbums()).Where(a => a.Artworks is not null).ToList();
        var art = withArt.Select(a => a.Id).ToHashSet();
        (SimpleTrackDto Seed, IReadOnlyList<SimpleTrackDto> Recs, SimpleTrackDto Pick)? best = null;
        foreach (var a in withArt.OrderBy(a => a.Name))
        {
            foreach (var t in (await api.Album(a.Id)).Tracks)
            {
                IReadOnlyList<SimpleTrackDto> recs;
                try { recs = Recommend.MoreLikeThis(await api.RecommendationsForTrack(t.Id), t); }
                catch (CoralApiException) { continue; } // not analysed
                if (recs.Count < 10 || !recs.Take(10).All(r => art.Contains(r.Album.Id))) continue;
                var pick = recs.Take(10).MaxBy(r => r.Title.Length)!;
                if (best is null || pick.Title.Length > best.Value.Pick.Title.Length) best = (t, recs, pick);
            }
        }
        return best ?? throw new InvalidOperationException("no track with 10 recommendations that all have covers");
    }

    private static async Task Draw(string theme)
    {
        var api = await RealServer.SignIn();
        var (seed, all, pick) = await PickSeed(api);
        // The rows rated from the menu: any but the playing one.
        var recs = all.Take(10).Where(r => r.Id != pick.Id).ToList();
        var album = seed.Album.Id;
        var albumTracks = (await api.Album(album)).Tracks.ToList();
        // Ratings this test makes on the shared server go again at the end; ones there before stay.
        var already = (await api.TrackRatings(seed.Id, null)).Select(r => r.Track.Id).ToHashSet();

        // From here on everything it makes is removed in finally, even when a step throws.
        var playlist = (await api.CreatePlaylist($"Rating design {theme}", albumTracks.Take(6).Select(t => t.Id).ToList())).Id;
        MainWindow? window = null;
        try
        {
            var view = await ViewShell.Create(api, name: "rating-view");
            var shell = view.Shell;
            window = view.Window();
            // An album track: no buttons.
            shell.Play([seed], 0, new PlaybackContext(PlaybackContextKind.Album, album));
            shell.NowPlayingOpen = true;
            await Pump(() => shell.NowPlaying.MoreLikeThis.Count > 0);
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
            Assert.False(Buttons(window).IsEffectivelyVisible);
            Snap(window, $"rate-album-track-{theme}");

            // A More like this pick: Dislike then Like between the title and the ···.
            shell.Player.PlayRecommendation(pick, null);
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
            Assert.True(shell.NowPlaying.CanRate);
            Assert.Equal(new RateContext(TrackRatingSource.MoreLikeThis, SeedTrackId: seed.Id), shell.NowPlaying.PlayingRate);
            Assert.True(Buttons(window).IsEffectivelyVisible);
            Assert.Equal("Rate this track", AutomationProperties.GetName(Buttons(window)));
            // The long title shows in full on two lines beside the buttons.
            var title = (TextBlock)Named<Button>(window, "TitleButton").Content!;
            Assert.Equal(pick.Title, title.Text);
            Assert.DoesNotContain(title.TextLayout.TextLines, l => l.HasCollapsed);
            Snap(window, $"rate-buttons-{theme}");

            await shell.NowPlaying.LikeCommand.ExecuteAsync(null);
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Contains(await api.TrackRatings(seed.Id, null), r => r.Track.Id == pick.Id && r.Rating == TrackRatingValue.Up && r.Source == TrackRatingSource.MoreLikeThis);
            Assert.Equal("Selected", AutomationProperties.GetItemStatus(Named<Button>(window, "LikeButton")));
            Snap(window, $"rate-liked-{theme}");

            await shell.NowPlaying.DislikeCommand.ExecuteAsync(null);
            await Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.True(shell.NowPlaying.Disliked);
            Assert.Contains(await api.TrackRatings(seed.Id, null), r => r.Track.Id == pick.Id && r.Rating == TrackRatingValue.Down);
            Snap(window, $"rate-disliked-{theme}");
            await shell.NowPlaying.DislikeCommand.ExecuteAsync(null);
            Assert.Null(shell.NowPlaying.Rating);
            Assert.DoesNotContain(await api.TrackRatings(seed.Id, null), r => r.Track.Id == pick.Id);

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
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
            Assert.Equal($"Coral will recommend more tracks like {recs[3].Title}", shell.Toast?.Line);
            Assert.Equal(shell.AlbumArt(recs[3].Album.Id), shell.Toast?.Cover);
            // The toast is centred over the player bar's Play, 20 above the bar.
            var toast = Named<Border>(window, "ToastPill");
            var play = window.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string is "Pause" or "Play");
            var toastBox = toast.TransformToVisual(window)!.Value.Transform(toast.Bounds.WithX(0).WithY(0).Center);
            var playBox = play.TransformToVisual(window)!.Value.Transform(play.Bounds.WithX(0).WithY(0).Center);
            Assert.Equal(playBox.X, toastBox.X, 1.0);
            Snap(window, $"rate-row-liked-toast-{theme}");

            // Reopened: Like is filled. Choosing it again removes the rating.
            shell.Toast = null;
            MenuHost.Show(text, shell.TrackMenu(row.Target), atPointer: false, underStart: true);
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Snap(window, $"rate-row-menu-liked-{theme}");
            MenuItem(window, "Like").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent));
            CloseMenus(window);
            await Pump(() => shell.Toast?.Line == "Rating removed");
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
            Snap(window, $"rate-row-removed-toast-{theme}");

            Assert.Equal(shell.AlbumArt(recs[3].Album.Id), shell.Toast?.Cover);
            await shell.RateRow(recs[4], TrackRatingValue.Down, row.Target.Rate!);
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
            Snap(window, $"rate-row-disliked-toast-{theme}");

            shell.RatingFailed();
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
            Snap(window, $"rate-failed-toast-{theme}");
            shell.Toast = null;

            // The playlist page's More like this: the same two items, rated for the playlist.
            shell.NowPlayingOpen = false;
            shell.OpenPlaylist(playlist, $"Rating design {theme}");
            await Pump(() => shell.CurrentPage is PlaylistPageViewModel { IsLoading: false, RecommendationsLoaded: true });
            await Pump(() => false, TimeSpan.FromMilliseconds(1500));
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
            window?.Close();
            foreach (var r in await api.TrackRatings(seed.Id, null))
                if (!already.Contains(r.Track.Id)) await api.ClearTrackRating(r.Track.Id, seed.Id, null);
            await api.DeletePlaylist(playlist); // its ratings go with it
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
