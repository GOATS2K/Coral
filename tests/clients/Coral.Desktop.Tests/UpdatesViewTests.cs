using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Settings › Updates (task 438) drawn by the real view in each state, light and dark, and the quiet notice on the
/// sidebar's Settings gear and the tablet rail. With CORAL_VIEW_OUT set, each is saved as updates-*.png.
/// </summary>
[Collection(nameof(Snapshots))]
public class UpdatesViewTests
{
    private static readonly string? Dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    /// <summary>A state of the card: its file name, what the view model holds, and the title and line it draws.</summary>
    private sealed record CardState(string Name, UpdateState State, string Line, double Fraction = 0);

    /// <summary>A theme and the file name suffix.</summary>
    private sealed record Theme(ThemeVariant Variant, string Name);

    /// <summary>Both only for pictures: drawing takes long.</summary>
    private static readonly Theme[] Themes = string.IsNullOrEmpty(Dir) ? [new(ThemeVariant.Dark, "dark")] : [new(ThemeVariant.Light, "light"), new(ThemeVariant.Dark, "dark")];

    // The titles of pull requests merged into main for the next release (its notes are built from them).
    private static readonly NoteSection[] Notes =
    [
        new("Features",
        [
            "Release Coral Desktop packages with the built-in server",
            "The server now adds the newer settings to older config files so they show in config.json",
            "Settings: show a Mac's own GPU in Sound analysis",
        ]),
        new("Bug fixes", ["Fixed signing in to the web app from other devices on your network"]),
    ];

    private static readonly CardState[] States =
    [
        new("idle", UpdateState.Idle, "Last checked today at 09:12."),
        new("checking", UpdateState.Checking, "Checking for updates…"),
        new("up-to-date", UpdateState.UpToDate, "Coral is up to date."),
        new("available", UpdateState.Available, "112 MB to download."),
        new("downloading", UpdateState.Downloading, "41% · 46 MB of 112 MB", 0.41),
        new("ready", UpdateState.Ready, "Restart Coral to finish the update."),
        new("ready-playing", UpdateState.Ready, "Restart Coral to finish the update."), // the same line while music plays
        new("check-failed", UpdateState.CheckFailed, "Couldn’t check for updates."),
        new("download-stopped", UpdateState.DownloadStopped, "The download stopped. Try again."),
        new("damaged", UpdateState.Damaged, "The files were damaged. Try again."),
        new("no-space", UpdateState.NoSpace, "This computer is out of space."),
        new("not-installed", UpdateState.NotInstalled, "The update didn’t install. Try again."),
        new("cant-update-here", UpdateState.CantUpdateHere, "Coral can’t update itself in this folder."),
        new("cant-update-translocated", UpdateState.CantUpdateHere, "Move Coral to Applications, then open it again."),
        new("needs-newer-server", UpdateState.NeedsNewerServer, "Update your server to 2.2 first."),
        new("off", UpdateState.Off, "This copy of Coral doesn’t update itself."),
    ];

    [AvaloniaFact]
    public async Task TheCardDrawsEachState()
    {
        // The coral service's real library when there is one (the kiruna box), else the fake API.
        var ui = await ViewShell.Create(RealServer.Url is null ? Make.Api() : await RealServer.SignIn(), name: "updates-view");
        var shell = ui.Shell;
        var window = ui.Window();
        var app = Application.Current!;
        var updates = shell.Updates;
        updates.Current = "2.1.0";
        try
        {
            var settings = new SettingsPageViewModel(shell);
            shell.Navigate(settings);
            await Pump(() => window.GetVisualDescendants().OfType<SettingsView>().Any() && !settings.IsLoading && settings.ServerVersion.Length > 0);
            foreach (var theme in Themes)
            {
                app.RequestedThemeVariant = theme.Variant;
                foreach (var s in States)
                {
                    Show(updates, s);
                    var card = Card(window);
                    // The card is near the end of the page: scroll there so all of it shows.
                    foreach (var v in window.GetVisualDescendants().OfType<ScrollViewer>()) v.ScrollToEnd();
                    await Pump(() => false, TimeSpan.FromMilliseconds(150));
                    Assert.Contains(updates.Title, Texts(card));
                    Assert.Contains(s.Line, Texts(card));
                    await Save(window, $"updates-{s.Name}-{theme.Name}.png");
                }
            }

            // The quiet notice: the dot on the sidebar's gear, then on the tablet rail's initial circle.
            Show(updates, States.Single(s => s.Name == "available"));
            shell.GoHomeCommand.Execute(null);
            await Pump(() => false, TimeSpan.FromSeconds(3));
            foreach (var theme in Themes)
            {
                app.RequestedThemeVariant = theme.Variant;
                await Pump(() => false, TimeSpan.FromMilliseconds(300));
                Assert.Contains(window.GetVisualDescendants().OfType<Ellipse>(), e => e.Classes.Contains("updateDot") && e.IsEffectivelyVisible);
                await Save(window, $"updates-notice-sidebar-{theme.Name}.png");
            }
            window.Width = 900;
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            foreach (var theme in Themes)
            {
                app.RequestedThemeVariant = theme.Variant;
                await Pump(() => false, TimeSpan.FromMilliseconds(300));
                await Save(window, $"updates-notice-rail-{theme.Name}.png");
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
        }
    }

    private static void Show(UpdatesViewModel updates, CardState s)
    {
        updates.Next = "2.2.0";
        updates.State = s.State;
        updates.Line = s.Line;
        updates.Fraction = s.Fraction;
        updates.Notes = Notes;
    }

    private static Border Card(Window window) => window.GetVisualDescendants().OfType<SettingsView>().Single()
        .GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("updates"));

    private static List<string> Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    private static async Task Save(Window window, string name)
    {
        if (Dir is not { Length: > 0 }) return;
        await Pump(() => false, TimeSpan.FromMilliseconds(300));
        window.CaptureRenderedFrame()?.Save(System.IO.Path.Combine(Dir, name));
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
