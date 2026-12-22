using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Settings › About drawn by the real view: the App and Server rows, light and dark, and an older server.</summary>
[Collection(nameof(Snapshots))]
public class SettingsAboutViewTests
{
    [AvaloniaFact]
    public async Task TheAboutGroupShowsTheAppAndTheServer()
    {
        var api = Make.Api();
        var ui = await ViewShell.Create(api, name: "about-view");
        var shell = ui.Shell;
        var window = ui.Window();
        var app = Application.Current!;
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        try
        {
            foreach (var (theme, t) in new[] { (ThemeVariant.Light, "light"), (ThemeVariant.Dark, "dark") })
            {
                app.RequestedThemeVariant = theme;
                var settings = await Open(shell, window);
                Assert.Equal(["App", "Server"], Labels(window));
                Assert.Contains(Values(window), v => v == settings.AppVersion);
                Assert.Contains(Values(window), v => v.StartsWith("0.2.0 · 39acfc7 · "));
                Assert.Null(UpdateLine(window));
                await Save(window, dir, $"settings-about-{t}.png");
            }

            // 0.2.1 is Coral's newest release; the fake server is on 0.2.0.
            api.ServerVersion(Arg.Any<CancellationToken>()).Returns(new ServerVersionDto
            {
                Version = "0.2.0", Commit = "39acfc7d2b1e4f0a9c8b7a6d5e4f3a2b1c0d9e8f", Date = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero), Latest = "0.2.1",
            });
            foreach (var (theme, t) in new[] { (ThemeVariant.Light, "light"), (ThemeVariant.Dark, "dark") })
            {
                app.RequestedThemeVariant = theme;
                await Open(shell, window);
                var line = UpdateLine(window);
                Assert.NotNull(line);
                Assert.Equal("Server update available: 0.2.1", line.Text);
                Assert.True(line.Bounds.Height > 0);
                // Under the About card, 8 below it.
                var card = ((Visual)line.Parent!).GetVisualChildren().OfType<Border>().Single(b => b.Classes.Contains("setCard"));
                Assert.Equal(card.Bounds.Bottom + 8, line.Bounds.Top, 1);
                await Save(window, dir, $"settings-about-update-{t}.png");
            }

            api.ServerVersion(Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, System.Net.HttpStatusCode.NotFound));
            await Open(shell, window);
            Assert.Contains("Older version", Values(window));
            await Save(window, dir, "settings-about-older.png");
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
        }
    }

    private static async Task<SettingsPageViewModel> Open(ShellViewModel shell, Window window)
    {
        var settings = new SettingsPageViewModel(shell);
        shell.Navigate(settings);
        await Pump(() => window.GetVisualDescendants().OfType<SettingsView>().Any(v => v.DataContext == settings) && !settings.IsLoading && settings.ServerVersion.Length > 0);
        foreach (var s in window.GetVisualDescendants().OfType<ScrollViewer>()) s.ScrollToEnd();
        await Pump(() => false, TimeSpan.FromMilliseconds(200));
        return settings;
    }

    /// <summary>The visible "Server update available" line, or null.</summary>
    private static TextBlock? UpdateLine(Window window) => window.GetVisualDescendants().OfType<SettingsView>().Single()
        .GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(b => b.Classes.Contains("serverUpdate") && b.IsEffectivelyVisible);

    private static List<string?> Labels(Window window) => window.GetVisualDescendants().OfType<SettingsView>().Single()
        .GetVisualDescendants().OfType<SelectableTextBlock>().Select(s => s.Parent).OfType<DockPanel>()
        .Select(d => d.Children.OfType<TextBlock>().FirstOrDefault(c => c is not SelectableTextBlock)?.Text).ToList();

    private static List<string> Values(Window window) => window.GetVisualDescendants().OfType<SettingsView>().Single()
        .GetVisualDescendants().OfType<SelectableTextBlock>().Where(s => s.Classes.Contains("version")).Select(s => s.Text ?? "").ToList();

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
