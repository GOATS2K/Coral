using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

// Runs the real app without a screen on the data folder in CORAL_DESKTOP_DATA. The first argument says how it ends. It
// prints "box: ..." for a message box and "toast: ..." for each toast. RUNNER_RECORD is the system's record of a crash of
// the run before.
var how = args[0];
// Windows writes its old code page to a pipe, which has no ’
Console.OutputEncoding = System.Text.Encoding.UTF8;
MessageBox.Override = (title, text) =>
{
    Console.WriteLine($"box: {title} | {text}");
    return true;
};
CrashRecords.Override = _ => Task.FromResult(Environment.GetEnvironmentVariable("RUNNER_RECORD"));
if (how == "no-mutex") SingleInstance.Override = () => throw new UnauthorizedAccessException("test: the mutex");

Coral.Desktop.Program.Run([], () => AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .AfterSetup(_ =>
    {
        if (how == "before-window") throw new InvalidOperationException("test: before the window");
        Dispatcher.UIThread.Post(WhenOpen, DispatcherPriority.Background);
    }));

void WhenOpen()
{
    var desktop = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
    var shell = (ShellViewModel)((MainWindow)desktop.MainWindow!).DataContext!;
    void Tell()
    {
        if (shell.Toast is { } toast) Console.WriteLine($"toast: {toast.Text}");
    }
    Tell();
    shell.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(ShellViewModel.Toast)) Tell();
    };
    // Time for the toasts of the start; a lookup without a record tries again after 10 s and stays silent.
    DispatcherTimer.RunOnce(() => End(desktop), TimeSpan.FromSeconds(1));
}

void End(IClassicDesktopStyleApplicationLifetime desktop)
{
    Console.WriteLine($"ending: {how}");
    switch (how)
    {
        case "close": desktop.MainWindow!.Close(); break;
        case "thread": new Thread(() => throw new InvalidOperationException("test: another thread")).Start(); break;
        case "abort":
            if (OperatingSystem.IsWindows()) WindowsAbort();
            else abort();
            break;
        case "closing-error":
            desktop.MainWindow!.Closed += (_, _) => throw new InvalidOperationException("test: while closing");
            desktop.Shutdown();
            break;
        case "survive":
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException("test: posted"));
            DispatcherTimer.RunOnce(() => desktop.Shutdown(), TimeSpan.FromSeconds(1));
            break;
        case "broken-window":
            var layers = (Avalonia.Controls.Panel)desktop.MainWindow!.GetVisualDescendants().First(v => v is Avalonia.Controls.Panel);
            layers.Children.Add(new NeverDraws());
            break;
        case "wait": break; // the test ends it
    }
}

// void abort(void) (stdlib.h): how native code ends a program.
[DllImport("libc")] static extern void abort();
[DllImport("ucrtbase", EntryPoint = "abort")] static extern void WindowsAbort();

/// <summary>A control that fails each time it is drawn.</summary>
internal sealed class NeverDraws : Avalonia.Controls.Control
{
    public override void Render(Avalonia.Media.DrawingContext context) => throw new InvalidOperationException("test: never draws");
}
