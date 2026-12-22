using Avalonia;
using Coral.Desktop.Services;
using Velopack;

namespace Coral.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack first: its install and uninstall hooks run and exit here. A downloaded update is installed only
        // after the user clicks Restart (Settings › Updates), never by itself at a start.
        try
        {
            VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] updates: Velopack didn't start: {e.Message}");
        }
        // The built-in server runs ffmpeg and ffprobe from PATH: the app's own copies come first. A Mac app opened from
        // Finder has no Homebrew on PATH, and Windows has no ffmpeg.
        UseOwnPrograms();
        // CI's check of a packaged app: no window, no lock, no log file (Services/PackageCheck.cs).
        if (args.Contains(PackageCheck.Argument))
        {
            Environment.ExitCode = PackageCheck.FromArguments(args, Console.Out);
            return;
        }
        // CI's update test: check, download and install from a folder, with no window (Services/UpdateFrom.cs).
        if (args.Contains(UpdateFrom.Argument))
        {
            Environment.ExitCode = UpdateFrom.FromArguments(args, Console.Out);
            return;
        }
        // A try copy of a task's branch keeps its built-in server's data in its own folder, however it was started.
        TryCopy.KeepServerDataApart();
        // One Coral per user: a second launch brings the first one's window forward and exits (before opening the log,
        // which the first one holds).
        using var instance = SingleInstance.TryAcquire(AppData.InstanceName);
        if (instance is null)
        {
            Console.Error.WriteLine("[Coral] Coral is already running: showing its window");
            var shown = SingleInstance.SignalExisting(AppData.InstanceName);
            // Otherwise this exit leaves no trace: the running Coral owns coral-desktop.log.
            LogFile.Launch(shown
                ? $"[Coral] pid {Environment.ProcessId}: Coral is already running; it answered and shows its window. Exiting."
                : $"[Coral] pid {Environment.ProcessId}: Coral is already running but didn't answer (see coral-desktop.log). Exiting.");
            return;
        }
        App.Instance = instance;
        // All of the app's diagnostics (stderr) also go to a file: on Windows there's no console to see them in.
        using var log = LogFile.Open();
        Console.SetError(log.Writer);
        Console.Error.WriteLine($"[Coral] Coral Desktop starting ({Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})");
        if (TryCopy.Task is { } task)
            Console.Error.WriteLine($"[Coral] try copy of task {task}: data in {AppData.Root}, server data in {Environment.GetEnvironmentVariable(TryCopy.ServerDataVariable)}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine($"[Coral] unhandled: {e.ExceptionObject}");
            log.Flush(TimeSpan.FromSeconds(2)); // the process is about to end
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Console.Error.WriteLine($"[Coral] unobserved task: {e.Exception}");
        // The library on this computer: its server starts now, beside Avalonia's own start, so Home waits less.
        if (new PreferencesStore().Load().Library == LibraryChoice.ThisComputer)
        {
            App.Local = new ThisComputer();
            _ = App.Local.Start();
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        // Closing the app stops the built-in server cleanly: workers, databases, then the data folder's lock.
        if (App.Local is { } local)
        {
            try
            {
                // On the thread pool: the UI thread's context is gone, and continuations posted to it would never run.
                if (!Task.Run(() => local.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(30)))
                    Console.Error.WriteLine("[Coral] the built-in server didn’t stop within 30 s");
            }
            catch (AggregateException e)
            {
                Console.Error.WriteLine($"[Coral] stopping the built-in server: {e.InnerException}");
            }
        }
    }

    /// <summary>Puts the app's folder first on PATH when it has ffmpeg (a package; a build without it changes nothing).</summary>
    private static void UseOwnPrograms()
    {
        var here = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        if (!File.Exists(Path.Combine(here, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"))) return;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        Environment.SetEnvironmentVariable("PATH", path.Length == 0 ? here : here + Path.PathSeparator + path);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = false })
            // Menus and the sort menu are drawn inside the window, so they flip to stay in it and keep their shadow.
            .With(new AvaloniaNativePlatformOptions { OverlayPopups = true })
            .With(new Win32PlatformOptions { OverlayPopups = true })
            .With(new X11PlatformOptions { OverlayPopups = true })
            .LogToTrace();
}
