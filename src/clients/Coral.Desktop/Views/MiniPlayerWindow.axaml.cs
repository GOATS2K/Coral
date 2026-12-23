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
        // Zoom: 320×456 times the zoom, and the same keys as the main window.
        void Size()
        {
            Width = 320 * Zoom.Shared.Value;
            Height = 456 * Zoom.Shared.Value;
        }
        Size();
        Zoom.Shared.PropertyChanged += OnZoom;
        Closed += (_, _) => Zoom.Shared.PropertyChanged -= OnZoom;
        void OnZoom(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Zoom.Value)) Size();
        }
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!e.Handled && _main?.DataContext is ViewModels.ShellViewModel shell && shell.HandleZoomKey(e.Key, e.KeySymbol, e.KeyModifiers)) e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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
