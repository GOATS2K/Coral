using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// The real views on the kiruna <c>coral</c> server (<see cref="RealServer"/>): Home and the first album, with real
/// covers and titles. Saves real-home.png and real-album.png to CORAL_VIEW_OUT. Returns at once without
/// KIRUNA_SERVICE_CORAL_URL, so CI and a plain dotnet test don't need a server. Copy it for a task's own screens.
/// </summary>
[Collection(nameof(Snapshots))]
public class RealServerViewTests
{
    [AvaloniaFact]
    public async Task HomeAndAnAlbumDrawRealMusic()
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "real-server");
        var shell = ui.Shell;
        var window = ui.Window();
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            Assert.Null(home.Error);
            Assert.False(home.NoMusic, "the server has no albums");
            await Save(window, dir, "real-home.png");

            home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson).OpenCommand.Execute(null);
            await Settle(shell);
            var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            Assert.Null(album.Error);
            Assert.NotEmpty(album.Tracks);
            await Save(window, dir, "real-album.png");
        }
        finally
        {
            window.Close();
            Motion.Override = null;
        }
    }

    /// <summary>The page and its extras loaded, then time for covers and cover colours.</summary>
    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string? dir, string name)
    {
        if (dir is not { Length: > 0 }) return;
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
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
