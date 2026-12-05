using Avalonia;
using Coral.Desktop.Services;

namespace Coral.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // All of the app's diagnostics (stderr) also go to a file: on Windows there's no console to see them in.
        using var log = LogFile.Open();
        Console.SetError(log.Writer);
        Console.Error.WriteLine($"[Coral] Coral Desktop starting ({Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine($"[Coral] unhandled: {e.ExceptionObject}");
            log.Flush(TimeSpan.FromSeconds(2)); // the process is about to end
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Console.Error.WriteLine($"[Coral] unobserved task: {e.Exception}");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = false })
            // W4 menus and the sort menu are drawn inside the window, so they flip to stay in it and keep their shadow.
            .With(new AvaloniaNativePlatformOptions { OverlayPopups = true })
            .With(new Win32PlatformOptions { OverlayPopups = true })
            .With(new X11PlatformOptions { OverlayPopups = true })
            .LogToTrace();
}
