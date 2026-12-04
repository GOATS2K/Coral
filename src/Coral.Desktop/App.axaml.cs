using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop;

public partial class App : Application
{
    private IAudioEngine? _engine;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var lighting = new Lighting(this);
            ShellViewModel? shell = null;
            _engine = new MpvEngine();
            var player = new Player(_engine, () => shell?.Api);
            shell = new ShellViewModel(player, new SessionStore(), lighting, new PreferencesStore());
            shell.ApplyAppearance(shell.Prefs.Appearance);
            var main = new MainWindow { DataContext = shell };
            desktop.MainWindow = main;
            desktop.ShutdownRequested += (_, _) => _engine?.Dispose();
            _ = player.Run();
            _ = shell.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
