using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Design shots for Home's "Not played yet" row on the kiruna <c>coral</c> server (<see cref="RealServer"/>).
/// Saves home-before-*.png and home-not-played-&lt;option&gt;-*.png to CORAL_VIEW_OUT. Returns at once without
/// KIRUNA_SERVICE_CORAL_URL. The row is put in by the test for the design; the view model fills it after approval.
/// </summary>
[Collection(nameof(Snapshots))]
public class NotPlayedYetViewTests
{
    [AvaloniaFact]
    public async Task NotPlayedYetDesign()
    {
        if (RealServer.Url is null) return;
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var api = await RealServer.SignIn();
        var ui = await ViewShell.Create(api, name: "not-played");
        var shell = ui.Shell;
        var window = ui.Window(1440, 1700);
        var app = Application.Current!;
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            var before = home.Sections.ToList();
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Save(window, dir, $"home-before-{Name(theme)}.png");
            }

            // Design data: real albums with a cover that aren't on Home already and have no play in the history.
            var shown = before.SelectMany(s => s.Cards).Select(c => c.Target).OfType<AlbumTarget>().Select(t => t.Id).ToHashSet();
            var played = (await api.RecentlyPlayed(100)).Select(r => r.Id).ToHashSet();
            var pool = (await api.AllAlbums()).Where(a => a.Artworks is not null && !shown.Contains(a.Id) && !played.Contains(a.Id)).ToList();
            var cards = pool.OrderBy(_ => Random.Shared.Next()).Take(6).Select(a => shell.AlbumCard(a)).ToList();
            var row = new CardSection("Not played yet", cards);

            var options = new (string Name, int Index)[]
            {
                ("after-new-to-you", before.FindIndex(s => s.Title == "New to you") + 1),
                ("after-recently-added", 1),
            };
            foreach (var (name, index) in options)
            {
                home.Sections.Clear();
                foreach (var s in before) home.Sections.Add(s);
                home.Sections.Insert(index, row);
                foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                {
                    app.RequestedThemeVariant = theme;
                    await Save(window, dir, $"home-not-played-{name}-{Name(theme)}.png");
                }
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
            Motion.Override = null;
        }
    }

    private static string Name(ThemeVariant t) => t == ThemeVariant.Light ? "light" : "dark";

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string dir, string name)
    {
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromSeconds(1.5));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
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
