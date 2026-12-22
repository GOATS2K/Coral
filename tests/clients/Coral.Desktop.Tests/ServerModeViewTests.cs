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
/// The screens "Use this computer" changes, drawn with a server on another computer, dark and light: sign-in,
/// Settings, Account, Music folders and Home with the player bar. It uses only what main has too, so the same file
/// draws the before shots on main. Needs KIRUNA_SERVICE_CORAL_URL (the branch's API) and CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class ServerModeViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task ServerModeScreens()
    {
        if (RealServer.Url is not { } url || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = await RealServer.SignIn();
        var ui = await ViewShell.Create(api, name: "server-mode-view");
        var shell = ui.Shell;
        var window = ui.Window();
        var albums = await api.Albums(5, 0);
        var album = await api.Album(albums.Data.First(a => a.Artists.Count > 0).Id);
        shell.Username = (await api.Me()).Username;
        try
        {
            foreach (var (theme, t) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
            {
                app.RequestedThemeVariant = theme;
                shell.Api = api;
                shell.Play(album.Tracks, 0, null);
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                await Save(window, $"server-home-playing-{t}.png");

                shell.Navigate(new SettingsPageViewModel(shell));
                await Settle(shell);
                await Save(window, $"server-settings-{t}.png");

                shell.Navigate(new AccountPageViewModel(shell));
                await Settle(shell);
                await Save(window, $"server-account-{t}.png");

                shell.Navigate(new MusicFoldersPageViewModel(shell));
                await Settle(shell);
                await Save(window, $"server-music-folders-{t}.png");

                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                ((HomePageViewModel)shell.CurrentPage!).NoMusic = true;
                await Save(window, $"server-home-empty-{t}.png");

                shell.Player.Reset();
                shell.Api = null;
                shell.SignIn.AskDelay = TimeSpan.FromHours(1);
                shell.SignIn.Server = $"{url.Host}:{url.Port}";
                window.Width = 1040;
                window.Height = 720;
                await Save(window, $"server-signin-{t}.png");
                window.Width = 1440;
                window.Height = 900;
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
            Motion.Override = null;
        }
    }

    internal static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(1.5));
    }

    internal static async Task Save(Window window, string name)
    {
        Directory.CreateDirectory(Dir!);
        await Pump(() => false, TimeSpan.FromMilliseconds(600));
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
    }

    internal static async Task Pump(Func<bool> until, TimeSpan max)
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
