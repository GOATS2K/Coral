using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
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

    /// <summary>How the run before this one ended, when it didn't close normally (<see cref="RunMark"/>).</summary>
    internal static Run? LastRun { get; set; }

    /// <summary>This run's mark; null in tests.</summary>
    internal static RunMark? Mark { get; set; }

    /// <summary>The settings store Program has read already: it knows whether that worked.</summary>
    internal static PreferencesStore? Preferences { get; set; }

    /// <summary>What Program still has open at the end: the log and the one-Coral-per-user lock.</summary>
    internal static Action? CloseFiles { get; set; }

    /// <summary>The library on this computer; Program stops its server once the window has closed.</summary>
    internal static ThisComputer? Local { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        MacApp.UseSrgb();
        // Before Avalonia makes its own ("About Avalonia"); MacMenu fills it in once there is a window.
        if (OperatingSystem.IsMacOS()) NativeMenu.SetMenu(this, MacMenu.AppMenu());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Avalonia.Logging.Logger.Sink = new ErrorNet.AvaloniaLog(Avalonia.Logging.Logger.Sink);
            ErrorNet.Attach(Dispatcher.UIThread);
            var lighting = new Lighting(this);
            ShellViewModel? shell = null;
            Startup("Avalonia ready");
            _engine = CreateEngine();
            Startup(_engine is NoAudioEngine ? "audio engine skipped (unavailable)" : "audio engine loaded");
            var player = new Player(_engine, () => shell?.Api);
            var preferences = Preferences ?? new PreferencesStore();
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
            if (OperatingSystem.IsMacOS()) UseMacMenus(main, shell);
            // Windows: Previous, Play/Pause and Next under the window's preview in the taskbar.
            TaskbarButtons.Attach(main, player);
            // Another launch asked for the window: bring this one forward instead of a second Coral.
            Instance?.Listen(() => Dispatcher.UIThread.Post(() =>
            {
                Console.Error.WriteLine($"[Coral] another launch asked for the window (state {main.WindowState}, visible {main.IsVisible}): showing it");
                main.ShowAgain();
            }));
            // The OS media controls (media keys, Windows' flyout, macOS Now Playing), once the window has a handle.
            MediaSessionBridge? media = null;
            // First at every way out: from here an error is no crash to tell the user about.
            desktop.Exit += (_, _) =>
            {
                ErrorNet.Closing();
                Mark?.End();
            };
            ErrorNet.Repair = () => WindowRepair.Start(() => desktop.Windows);
            ErrorNet.Show = () => shell.ShowToast(Problems.ErrorToast(ShowLog));
            var opened = false;
            main.Opened += (_, _) =>
            {
                Startup("main window shown");
                if (opened) return; // it opens again after a close on macOS
                opened = true;
                ErrorNet.WindowOpened();
                TellAboutTheLastRun(shell).Forget();
                if (preferences.Failed) shell.ShowToast(Problems.SettingsToast(ShowLog));
            };
            main.Opened += (_, _) => media ??= new MediaSessionBridge(player, MediaSessions.Create(main), t => shell.AlbumArt(t.Album.Id, "Medium"), ImageStore.Shared.Bytes,
                async album => shell.Api is { } api ? (await api.Album(album)).ArtistLine() : null);
            shell.CoverChanged += () => media?.ShowAgain();
            desktop.ShutdownRequested += (_, _) =>
            {
                // Each caught here: the error net keeps the app running, and then Coral could not be closed.
                // The play heard here, if the server answers fast. A play past its threshold was reported already.
                Guard.Attempt(() => player.EndPlayNow(TimeSpan.FromMilliseconds(500)), "ending the play");
                Guard.Attempt(() => media?.Dispose(), "closing the media controls");
            };
            // Every way out comes by here. A restart from inside Coral and SIGTERM don't raise ShutdownRequested.
            desktop.Exit += (_, _) => _engine?.Dispose();
            desktop.Exit += (_, _) => downloads.Close();
            // Linux and macOS: SIGTERM (logout, `kill`) closes the app as its window does, so the built-in server
            // stops cleanly (Program disposes it once the lifetime ends).
            if (!OperatingSystem.IsWindows())
                _sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, signal =>
                {
                    signal.Cancel = true;
                    Console.Error.WriteLine("[Coral] SIGTERM: closing");
                    Dispatcher.UIThread.Post(() => desktop.Shutdown());
                });
            // Every way out keeps the music for the next start. Closed before its library opened: what was kept stays.
            string? expected = null;
            desktop.Exit += (_, _) => new ResumeStore().Save(new ResumeState(expected, player.Snapshot() ?? shell.ResumeState));
            // The normal close (the built-in server stops cleanly). Velopack goes on once this process has exited.
            void CloseToRestart(string? version)
            {
                expected = version;
                player.SetPaused(true);
                desktop.Shutdown();
            }
            // The GPU files load when the process starts, so with the built-in server all of Coral restarts.
            shell.RestartApp = () =>
            {
                if (!AppRestart.StartAgainOnExit()) return false;
                Dispatcher.UIThread.Post(() => CloseToRestart(null));
                return true;
            };
            shell.OpenLink = url => main.Launcher.LaunchUriAsync(new Uri(url)).Forget();
            // Settings › Updates (Services/UpdateController.cs), and the music as it was when Coral closed.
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
                OpenRelease = url => Dispatcher.UIThread.Post(() => shell.OpenLink(url)),
                // Only from the Restart button.
                Restart = release => Dispatcher.UIThread.Post(() => CloseToRestart(release.Version)),
            });
            desktop.ShutdownRequested += (_, _) => _updates.DisposeAsync().AsTask().Forget();
            if (!OperatingSystem.IsWindows()) desktop.Exit += (_, e) => EndHere(e.ApplicationExitCode);
            player.Run().Forget();
            shell.Start().Forget();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The end of Coral on macOS and Linux, however it was asked to quit: everything is stopped and written, then the
    /// process ends. It runs last: the windows have closed and saved their place. The usual way out (Avalonia's dispatcher
    /// stops, Program returns, the C library's exit() runs) can crash on both:
    /// - macOS: Quit in the Dock, a logout and a restart call exit() from inside this event, so Program never goes on. And
    ///   exit() runs Avalonia's native destructors after .NET has let go of the thread, one of them calls .NET, and .NET 11
    ///   aborts (https://github.com/AvaloniaUI/Avalonia/issues/22062). Avalonia fixed it in 12; 11.3.24 still has it.
    /// - Linux: with an input method (IBus, the default on Ubuntu, or Fcitx), Avalonia hears of every program that comes to
    ///   or leaves the session bus, on the bus's own thread, and tells the dispatcher. Once that has stopped, the D-Bus
    ///   library's thread ends in an unhandled TaskCanceledException. Coral itself leaves the bus as it quits (its media
    ///   controls), so this happened on every close. From here the dispatcher never stops.
    /// </summary>
    private static void EndHere(int exitCode)
    {
        StopLocal();
        CloseFiles?.Invoke();
        if (OperatingSystem.IsMacOS()) MacApp.EndProcess(exitCode);
        Environment.Exit(exitCode);
    }

    /// <summary>How long quitting may take. The databases survive a harder end: both keep a log of unfinished writes.</summary>
    private static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(10);

    /// <summary>Stops the built-in server and waits for it, once.</summary>
    internal static void StopLocal()
    {
        if (Local is not { } local) return;
        Local = null;
        try
        {
            // On the thread pool: continuations posted to the UI thread would never run, as it waits here.
            if (!Task.Run(() => local.DisposeAsync().AsTask()).Wait(StopLimit))
                Console.Error.WriteLine($"[Coral] the built-in server didn’t stop within {StopLimit.TotalSeconds} s");
        }
        catch (AggregateException e)
        {
            Console.Error.WriteLine($"[Coral] stopping the built-in server: {e.InnerException}");
        }
    }

    /// <summary>The menu bar, and a click on the Dock icon, which brings back the closed window.</summary>
    private void UseMacMenus(MainWindow main, ShellViewModel shell)
    {
        MacApp.KeepOwnFullScreenItem();
        _ = new MacMenu(main, shell, NativeMenu.GetMenu(this) ?? MacMenu.AppMenu());
        if (this.TryGetFeature<IActivatableLifetime>() is not { } activation) return;
        activation.Activated += (_, e) =>
        {
            // With a window open, macOS itself brings it forward (or out of the Dock).
            if (e.Kind == ActivationKind.Reopen && main is { IsVisible: false, ShowsMiniPlayer: false }) main.ShowAgain();
        };
    }

    private static void ShowLog() => FileReveal.Show(LogFile.CurrentPath);

    /// <summary>macOS writes its crash report some seconds after the crash, and the user may start Coral at once.</summary>
    private static readonly TimeSpan LateRecord = TimeSpan.FromSeconds(10);

    /// <summary>One message when the last run ended in a crash. Without proof of one, only a line in the log.</summary>
    private static async Task TellAboutTheLastRun(ShellViewModel shell)
    {
        if (LastRun is not { } run) return;
        LastRun = null;
        if (!run.Crashed)
        {
            var record = await CrashRecords.Find(run);
            if (record is null)
            {
                await Task.Delay(LateRecord);
                record = await CrashRecords.Find(run);
            }
            Console.Error.WriteLine($"[Coral] the last run (process {run.ProcessId}, started {run.Started}) didn't close normally: {record ?? "no crash record"}");
            if (record is null) return;
        }
        shell.ShowToast(Problems.ClosedToast(ShowLog));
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
