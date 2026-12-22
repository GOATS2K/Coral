using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using static Coral.Desktop.Tests.ServerModeViewTests;

namespace Coral.Desktop.Tests;

/// <summary>
/// "Use this computer", dark and light: the first start's choice, starting, the two problems, then the library on this
/// computer (Home without Play on, the empty library, a missing music folder, Settings, Account and Music folders).
/// The library is the branch's API (KIRUNA_SERVICE_CORAL_URL), drawn as if it were the built-in server. Needs
/// CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class ThisComputerViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task ThisComputerScreens()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var api = await RealServer.SignIn();
        var ui = await ViewShell.Create(api, name: "this-computer-view");
        var shell = ui.Shell;
        var window = ui.Window();
        var albums = await api.Albums(5, 0);
        var album = await api.Album(albums.Data.First(a => a.Artists.Count > 0).Id);
        var folder = (await api.MusicFolders()).First().Path;
        shell.Username = (await api.Me()).Username;
        try
        {
            foreach (var (theme, t) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
            {
                app.RequestedThemeVariant = theme;

                // First start, in the sign-in window size.
                shell.Api = null;
                window.Width = 1040;
                window.Height = 720;
                var welcome = new WelcomeViewModel(shell);
                shell.Welcome = welcome;
                await Save(window, $"welcome-{t}.png");
                welcome.Starting = true;
                await Save(window, $"welcome-starting-{t}.png");
                welcome.Starting = false;
                welcome.Problem = LocalProblem.InUse;
                await Save(window, $"welcome-in-use-{t}.png");
                welcome.Problem = LocalProblem.StartFailed;
                await Save(window, $"welcome-start-failed-{t}.png");
                shell.Welcome = null;
                window.Width = 1440;
                window.Height = 900;

                // The library on this computer.
                shell.Api = api;
                shell.OnThisComputer = true;
                shell.UsesThisComputer = true;
                shell.Play(album.Tracks, 0, null);
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                await Save(window, $"local-home-playing-{t}.png");

                shell.Navigate(new SettingsPageViewModel(shell));
                await Settle(shell);
                await Save(window, $"local-settings-{t}.png");

                var account = new AccountPageViewModel(shell);
                shell.Navigate(account);
                await Settle(shell);
                account.HasPassword = false;
                await Save(window, $"local-account-{t}.png");

                // A music folder is gone: Home's notice, and its row in Music folders.
                shell.SetMissingFolders([folder]);
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                await Save(window, $"local-home-missing-folder-{t}.png");
                shell.Navigate(new MusicFoldersPageViewModel(shell));
                await Settle(shell);
                await Save(window, $"local-music-folders-missing-{t}.png");
                shell.SetMissingFolders([]);
                shell.Navigate(new MusicFoldersPageViewModel(shell));
                await Settle(shell);
                await Save(window, $"local-music-folders-{t}.png");

                // The folder picker was closed with nothing picked: Home's empty library.
                shell.Player.Reset();
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                ((HomePageViewModel)shell.CurrentPage!).NoMusic = true;
                await Save(window, $"local-home-empty-{t}.png");

                // A Coral server on the same data folder stopped: the can't-reach card, as for any server on this computer.
                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                shell.OnThisComputer = false;
                shell.GoOffline();
                await Save(window, $"local-server-stopped-{t}.png");
                shell.Offline = false;

                // Settings with a server: Library's menu open.
                shell.UsesThisComputer = false;
                var settings = new SettingsPageViewModel(shell);
                shell.Navigate(settings);
                await Settle(shell);
                var view = window.GetVisualDescendants().OfType<Views.SettingsView>().First();
                var menu = Views.MenuHost.Show(view.LibraryButton, settings.LibraryMenu(), atPointer: false, width: 220);
                await Save(window, $"server-settings-library-menu-{t}.png");
                menu.Close();
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
            Motion.Override = null;
        }
    }
}
