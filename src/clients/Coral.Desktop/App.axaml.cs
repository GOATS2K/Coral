using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.Markup.Xaml;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop;

public partial class App : Application
{
    private IAudioEngine? _engine;
    private System.Runtime.InteropServices.PosixSignalRegistration? _sigterm;
    private UpdateController? _updates;

    /// <summary>Set by Program when this process is the one Coral (<see cref="SingleInstance"/>); null in tests.</summary>
    internal static SingleInstance? Instance { get; set; }

    /// <summary>The library on this computer; Program stops its server once the window has closed.</summary>
    internal static ThisComputer? Local { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var lighting = new Lighting(this);
            ShellViewModel? shell = null;
            Startup("Avalonia ready");
            _engine = CreateEngine();
            Startup(_engine is NoAudioEngine ? "audio engine skipped (unavailable)" : "audio engine loaded");
            var player = new Player(_engine, () => shell?.Api);
            var preferences = new PreferencesStore();
            var downloads = new DownloadStore(() => shell?.Api, preferences.Load().DownloadLocation);
            DownloadStore.Current = downloads;
            Services.AppData.MoveOldCache();
            var cache = Services.AppData.Cache;
            // The library on this computer: Coral's built-in server in this process (started by the shell when used).
            Local ??= new ThisComputer();
            ImageStore.Shared.UseThisComputer(Local.Handler);
            shell = new ShellViewModel(player, new SessionStore(), lighting, preferences, downloads, cache, Local);
            shell.ApplyAppearance(shell.Prefs.Appearance);
            var main = new MainWindow { DataContext = shell };
            LinuxTitleBar.Attach(main);
            desktop.MainWindow = main;
            // Windows: Previous, Play/Pause and Next under the window's preview in the taskbar.
            TaskbarButtons.Attach(main, player);
            // Another launch asked for the window: bring this one forward instead of a second Coral.
            Instance?.Listen(() => Dispatcher.UIThread.Post(() =>
            {
                Console.Error.WriteLine($"[Coral] another launch asked for the window (state {main.WindowState}, visible {main.IsVisible}): showing it");
                if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
                main.Show();
                main.Activate();
            }));
            // The OS media controls (media keys, Windows' flyout, macOS Now Playing), once the window has a handle.
            MediaSessionBridge? media = null;
            main.Opened += (_, _) => Startup("main window shown");
            main.Opened += (_, _) => media ??= new MediaSessionBridge(player, MediaSessions.Create(main), t => shell.AlbumArt(t.Album.Id, "Medium"), ImageStore.Shared.Bytes,
                async album => shell.Api is { } api ? (await api.Album(album)).ArtistLine() : null);
            desktop.ShutdownRequested += (_, _) =>
            {
                // The play heard here, if the server answers fast. A play past its threshold was reported already.
                player.EndPlayNow(TimeSpan.FromMilliseconds(500));
                media?.Dispose();
                _engine?.Dispose();
            };
            // Linux and macOS: SIGTERM (logout, `kill`) closes the app as its window does, so the built-in server
            // stops cleanly (Program disposes it once the lifetime ends).
            if (!OperatingSystem.IsWindows())
                _sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, signal =>
                {
                    signal.Cancel = true;
                    Console.Error.WriteLine("[Coral] SIGTERM: closing");
                    Dispatcher.UIThread.Post(() => desktop.Shutdown());
                });
            // Settings › Updates (Services/UpdateController.cs). After a restart for an update, the music as it was.
            var resume = new ResumeStore().Take();
            shell.ResumeState = resume?.Player;
            _updates = new UpdateController(shell.Updates, new VelopackUpdater(), new UpdateControllerOptions
            {
                Post = a => Dispatcher.UIThread.Post(a),
                Daily = UpdateSettings.DailyCheck(),
                LastChecked = shell.Prefs.UpdateChecked,
                SaveChecked = at => Dispatcher.UIThread.Post(() => shell.SavePrefs(shell.Prefs with { UpdateChecked = at })),
                ServerVersion = shell.UpdateServerVersion,
                Expected = resume?.Expected,
                OpenRelease = url => Dispatcher.UIThread.Post(() => _ = main.Launcher.LaunchUriAsync(new Uri(url))),
                // Only from the Restart button: where the music is, paused, then the normal close (the built-in server
                // stops cleanly) and Velopack installs once this process has exited.
                Restart = release => Dispatcher.UIThread.Post(() =>
                {
                    new ResumeStore().Save(new ResumeState(release.Version, player.Snapshot()));
                    player.SetPaused(true);
                    desktop.Shutdown();
                }),
            });
            desktop.ShutdownRequested += (_, _) => _ = _updates.DisposeAsync().AsTask();
            _ = player.Run();
            _ = shell.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>A startup step and how long after launch it came (the log otherwise says nothing until the window).</summary>
    private static void Startup(string step) =>
        Console.Error.WriteLine($"[Coral] startup: {step} at {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds:0.00} s");

    /// <summary>libmpv, or, when it can't be loaded, an engine that plays nothing, so the window still opens.</summary>
    internal static IAudioEngine CreateEngine(Func<IAudioEngine>? make = null)
    {
        try
        {
            return (make ?? (() => new MpvEngine()))();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] audio engine unavailable, starting without playback: {e}");
            return new NoAudioEngine(FailureOf(e));
        }
    }

    /// <summary>The audio engine failure an exception stands for, wherever it was wrapped.</summary>
    internal static AudioEngineFailure FailureOf(Exception e)
    {
        for (Exception? x = e; x is not null; x = x.InnerException)
            if (x is AudioEngineException { Failure: var failure }) return failure;
        return e is DllNotFoundException
            ? new AudioEngineFailure(AudioEngineProblem.NotFound, LibMpv.FileName, [System.IO.Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)])
            : new AudioEngineFailure(AudioEngineProblem.StartFailed, LibMpv.FileName, []);
    }
}
