using Avalonia;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// View tests start here: a signed-in shell as the app would have it, for a test that draws real views (run it in an
/// <c>[AvaloniaFact]</c>). It always has a <see cref="Lighting"/>, so the <c>Now.*</c> and <c>Page.*</c> accent
/// brushes exist and hold the coral default (<see cref="CoverColors.None"/>; the fake API serves no covers, so they stay
/// coral), and primary buttons, ticks and the player bar draw in colour. The API defaults to <see cref="Make.Api()"/>,
/// whose <c>Me()</c>, playlists and hidden tracks are stubbed, so the sign-in loads run clean.
/// </summary>
internal sealed record ViewShell(ShellViewModel Shell, Player Player, ICoralApi Api, Lighting Lighting)
{
    public static async Task<ViewShell> Create(ICoralApi? api = null, IAudioEngine? engine = null, string name = "view",
        PreferencesStore? preferences = null, DownloadStore? downloads = null, TimeProvider? time = null)
    {
        api ??= Make.Api();
        var lighting = new Lighting(Application.Current!);
        ShellViewModel? shell = null;
        var player = new Player(engine ?? new FakeEngine(), () => shell?.Api, time) { Autoplay = false };
        shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, $"coral-{name}", Guid.NewGuid().ToString("N"))),
            lighting, preferences, downloads) { Api = api };
        // As App does: the views grey out what isn't downloaded from this store.
        DownloadStore.Current = shell.Downloads;
        // The two loads a real sign-in (ShellViewModel.Open) starts; not Open itself, which connects the real hub.
        await shell.LoadSidebar();
        await shell.LoadExcludedTracks();
        return new ViewShell(shell, player, api, lighting);
    }

    /// <summary>A shown main window on the shell; the caller closes it.</summary>
    public MainWindow Window(int width = 1440, int height = 900)
    {
        var window = new MainWindow { DataContext = Shell, Width = width, Height = height };
        window.Show();
        return window;
    }
}
