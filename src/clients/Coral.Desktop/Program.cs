using System.Globalization;
using Avalonia;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Velopack;

namespace Coral.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => Run(args, BuildAvaloniaApp);

    /// <param name="build">Coral.Desktop.Tests.Runner gives one that draws without a screen.</param>
    internal static void Run(string[] args, Func<AppBuilder> build)
    {
        // Coral writes and reads numbers the same way on every system. Only release dates follow the system's language.
        ReleaseDate.SystemCulture = CultureInfo.CurrentCulture;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        // Velopack first: its install and uninstall hooks run and exit here. A downloaded update is installed only
        // after the user clicks Restart (Settings › Updates), never by itself at a start.
        try
        {
            var velopack = VelopackApp.Build().SetAutoApplyOnStartup(false);
            if (OperatingSystem.IsLinux()) velopack.SetLocator(new LinuxUpdateFolder(Path.Combine(AppData.Cache, "updates")));
            velopack.Run();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] updates: Velopack didn't start: {e.Message}");
        }
        // The built-in server runs ffmpeg and ffprobe by name. .NET looks next to the app before PATH, so the
        // package's own copies are used. A Mac app opened from Finder has no Homebrew on PATH, and Windows has no ffmpeg.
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
        // Before anything of the start that can fail, so an error there is told too.
        LogFile? opened = null;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var error = $"[Coral] unhandled: {e.ExceptionObject}";
            Console.Error.WriteLine(error);
            // The process is about to end. Before the log is open, a running Coral may own its file.
            if (opened is null) LogFile.Launch(error);
            else opened.Flush(TimeSpan.FromSeconds(2));
            App.Mark?.Crashed();
            // With no window, a message box is all the user would see. Then the next start has nothing to add.
            if (ErrorNet.Starting && MessageBox.Show(Problems.CantStart, Problems.StartFailed(opened?.Path ?? LogFile.LaunchesPath))) App.Mark?.End();
        };
        TaskScheduler.UnobservedTaskException += (_, e) => ErrorNet.Unobserved(e.Exception);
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
        try
        {
            opened = LogFile.Open();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Guard.Log("couldn't open the log", e);
            MessageBox.Show(Problems.CantStart, Problems.CantWrite(AppData.Root));
            Environment.ExitCode = 1;
            return;
        }
        // All of the app's diagnostics (stderr) also go to a file: on Windows there's no console to see them in.
        using var log = opened;
        Console.SetError(log.Writer);
        App.CloseFiles = () =>
        {
            instance.Dispose();
            // Until it has closed its pipes: on macOS and Linux those are files that other launches look for.
            Task.WaitAny([instance.Served], TimeSpan.FromSeconds(1));
            log.Dispose();
        };
        Console.Error.WriteLine($"[Coral] Coral Desktop starting ({Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})");
        if (TryCopy.Task is { } task)
            Console.Error.WriteLine($"[Coral] try copy of task {task}: data in {AppData.Root}, server data in {Environment.GetEnvironmentVariable(TryCopy.ServerDataVariable)}");
        App.Mark = new RunMark();
        App.LastRun = App.Mark.Begin();
        LinuxAppEntry.Update();
        // The library on this computer: its server starts now, beside Avalonia's own start, so Home waits less.
        App.Preferences = new PreferencesStore();
        if (App.Preferences.Load().Library == LibraryChoice.ThisComputer)
        {
            App.Local = new ThisComputer();
            App.Local.Start().Forget();
        }
        build().StartWithClassicDesktopLifetime(args);
        // An error while the windows close skips the lifetime's Exit.
        App.Mark.End();
        // Closing the app stops the built-in server cleanly: workers, databases, then the data folder's lock.
        App.StopLocal();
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
