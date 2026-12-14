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
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>W22/W23 drawn by the real views: the Settings row with its count, and the Hidden from recommendations page.</summary>
[Collection(nameof(Snapshots))]
public class HiddenTracksViewTests
{
    [AvaloniaFact]
    public async Task SettingsAndThePageDrawTheHiddenTracks()
    {
        var api = Make.Api();
        var hidden = new[] { Make.Track("Starlight", artist: "Lenzman"), Make.Track("Golden Hour", artist: "Ivy Lab") }
            .Select(t => new ExcludedTrackDto { Track = t, Artworks = null, ExcludedAt = DateTimeOffset.UnixEpoch }).ToList();
        api.ExcludedTracks(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ExcludedTrackDto>>(hidden));
        api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>([]));
        api.Me(Arg.Any<CancellationToken>()).Returns(new UserDto { Id = Guid.NewGuid(), Username = "tester", Role = UserRole.User });
        api.Devices(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<DeviceDto>>([]));

        var player = new Player(new FakeEngine(), () => api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-hidden-view", Guid.NewGuid().ToString("N"))), new Coral.Desktop.Theme.Lighting(Application.Current!)) { Api = api };
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        try
        {
            await shell.LoadExcludedTracks();
            var settings = new SettingsPageViewModel(shell);
            shell.Navigate(settings);
            await Pump(() => window.GetVisualDescendants().OfType<SettingsView>().Any() && !settings.IsLoading);
            var view = window.GetVisualDescendants().OfType<SettingsView>().Single();
            var row = view.GetVisualDescendants().OfType<Button>().Single(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Hidden from recommendations"));
            Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "2" && t.IsEffectivelyVisible);
            await Save(window, dir, "settings-hidden-row.png");

            row.Command!.Execute(null);
            await Pump(() => shell.CurrentPage is HiddenTracksPageViewModel { IsLoading: false } p && p.HasRows);
            var page = window.GetVisualDescendants().OfType<HiddenTracksView>().Single();
            var texts = page.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            Assert.Contains("Coral leaves these tracks out of More like this, radio and playlist suggestions.", texts);
            Assert.Contains("Starlight", texts);
            Assert.Contains("Lenzman · Album", texts);
            Assert.DoesNotContain("Couldn’t load your hidden tracks.", texts);
            var pills = page.GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == "Recommend again").ToList();
            Assert.Equal(2, pills.Count);
            Assert.Equal("Recommend Starlight again", AutomationProperties.GetName(pills[0]));
            await Save(window, dir, "hidden-tracks.png");

            api.ExcludedTracks(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ExcludedTrackDto>>([]));
            var empty = new HiddenTracksPageViewModel(shell);
            shell.Navigate(empty);
            await Pump(() => !empty.IsLoading && empty.IsEmpty);
            await Pump(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "To hide a track, open its menu and choose “Don’t recommend this track”."));
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "To hide a track, open its menu and choose “Don’t recommend this track”.");
            await Save(window, dir, "hidden-tracks-empty.png");

            api.ExcludedTracks(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, System.Net.HttpStatusCode.InternalServerError));
            var failed = new HiddenTracksPageViewModel(shell);
            shell.Navigate(failed);
            await Pump(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == "Couldn’t load your hidden tracks."));
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "Couldn’t load your hidden tracks.");
            await Save(window, dir, "hidden-tracks-failed.png");
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task Save(Window window, string? dir, string name)
    {
        if (dir is not { Length: > 0 }) return;
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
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
