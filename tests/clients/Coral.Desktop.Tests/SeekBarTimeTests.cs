using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>Settings › Now playing › Time: the time left or the total time at the right end of the seek bar.</summary>
[Collection(nameof(Snapshots))]
public class SeekBarTimeTests
{
    private readonly PreferencesStore _preferences = new(Path.Combine(TestTemp.Root, "seek-bar-time", Guid.NewGuid().ToString("N")));

    [AvaloniaFact]
    public async Task ItSwitchesFromTheBarAndFromSettingsAndIsKept()
    {
        var engine = new FakeEngine();
        var ui = await ViewShell.Create(engine: engine, preferences: _preferences);
        var window = ui.Window(1280, 860);
        try
        {
            ui.Shell.Play([Make.Track("Need U", seconds: 308)], 0, null);
            ui.Player.Handle(engine.Loaded);
            ui.Player.Handle(new EngineEvent.Duration(308));
            ui.Player.Handle(new EngineEvent.Position(92));
            var settings = new SettingsPageViewModel(ui.Shell);
            ui.Shell.Navigate(settings);
            await ServerModeViewTests.Pump(() => window.GetVisualDescendants().OfType<SettingsView>().Any() && !settings.IsLoading, TimeSpan.FromSeconds(10));
            var view = window.GetVisualDescendants().OfType<SettingsView>().Single();
            var row = view.FindControl<Button>("SeekBarTimeButton")!;
            var time = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "EndTimeButton");

            Assert.Equal("-3:36", Text(time));
            Assert.Contains("Remaining", Texts(row));
            await Save(window, "remaining");


            time.Command!.Execute(null);
            await ServerModeViewTests.Pump(() => Text(time) == "5:08", TimeSpan.FromSeconds(5));
            Assert.Equal("5:08", Text(time));
            Assert.Contains("Total", Texts(row));
            Assert.Equal(SeekBarTime.Total, _preferences.Load().SeekBarTime);
            view.ShowSeekBarTimeMenu();
            await Save(window, "total-menu");

            settings.SeekBarTimeMenu()[0].Pick!();
            Assert.Equal("-3:36", ui.Shell.NowPlaying.EndTime);
            settings.SeekBarTimeMenu()[1].Pick!();
            Assert.Equal([false, true], settings.SeekBarTimeMenu().Select(m => m.Checked == true));
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
        }

        // The next start.
        var again = await ViewShell.Create(preferences: _preferences);
        Assert.Equal(SeekBarTime.Total, again.Shell.NowPlaying.SeekBarTime);
    }

    private static string? Text(Button b) => b.GetVisualDescendants().OfType<TextBlock>().First().Text;
    private static IEnumerable<string?> Texts(Visual v) => v.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);

    private static async Task Save(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is not { Length: > 0 } dir) return;
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(700));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"seek-{name}.png"));
    }
}
