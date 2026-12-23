using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace Coral.Desktop.Views;

/// <summary>The 320×456 mini player. Its expand circle brings back the full window; closing it does the same.</summary>
public partial class MiniPlayerWindow : Window
{
    private readonly MainWindow _main;

    public MiniPlayerWindow() : this(null!)
    {
    }

    public MiniPlayerWindow(MainWindow main)
    {
        _main = main;
        AvaloniaXamlLoader.Load(this);
        Title = Services.TryCopy.Title;
        LinuxTitleBar.Attach(this);
        Playback.TaskbarButtons.Attach(this, (main?.DataContext as ViewModels.ShellViewModel)?.Player);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaChromeHints = OperatingSystem.IsMacOS() ? ExtendClientAreaChromeHints.PreferSystemChrome : ExtendClientAreaChromeHints.NoChrome;
            ExtendClientAreaTitleBarHeightHint = OperatingSystem.IsMacOS() ? 44 : -1;
        }
        this.FindControl<Button>("ExpandButton")!.Click += (_, _) => _main.CloseMiniPlayer();
        this.FindControl<Border>("DragArea")!.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
        };
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Closing the mini player goes back to the full window rather than quitting. When Coral or the computer shuts
        // down it closes: cancelling here would stop that.
        if (e is { IsProgrammatic: false, CloseReason: WindowCloseReason.WindowClosing } && _main is not null)
        {
            e.Cancel = true;
            _main.CloseMiniPlayer();
        }
        base.OnClosing(e);
    }
}
