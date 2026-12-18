using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Key and BPM (plan 320) on the kiruna <c>coral</c> server's real music: the first Home album with analysed tracks,
/// with both columns on, then Track details for its first analysed track. Saves real-key-bpm-album.png and
/// real-key-bpm-details.png to CORAL_VIEW_OUT. Returns at once without KIRUNA_SERVICE_CORAL_URL.
/// </summary>
[Collection(nameof(Snapshots))]
public class RealServerKeyBpmViewTests
{
    [AvaloniaFact]
    public async Task AnAnalysedAlbumShowsItsKeysAndBpm()
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "real-key-bpm");
        var shell = ui.Shell;
        var window = ui.Window();
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        try
        {
            shell.TrackInfo.ShowKey = shell.TrackInfo.ShowBpm = true;
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            var albums = home.Sections.SelectMany(s => s.Cards).Where(c => c.Target is AlbumTarget).Take(12).ToList();
            AlbumPageViewModel? analysed = null;
            foreach (var card in albums)
            {
                card.OpenCommand.Execute(null);
                await Settle(shell);
                if (shell.CurrentPage is AlbumPageViewModel a && a.Tracks.Any(t => t.Track.Key is not null && t.Track.Bpm is not null)) { analysed = a; break; }
            }
            Assert.NotNull(analysed);
            await Save(window, dir, "real-key-bpm-album.png");
            var track = analysed.Tracks.First(t => t.Track.Key is not null).Track;
            shell.ShowTrackDetails(track);
            await Pump(() => false, TimeSpan.FromSeconds(1));
            await Save(window, dir, "real-key-bpm-details.png");
            shell.CloseModalCommand.Execute(null);
        }
        finally
        {
            window.Close();
            Motion.Override = null;
        }
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(1));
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
