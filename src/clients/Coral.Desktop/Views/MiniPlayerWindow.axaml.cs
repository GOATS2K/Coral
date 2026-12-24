using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace Coral.Desktop.Views;

/// <summary>The 320×456 mini player. Its expand circle brings back the full window; closing it does the same.</summary>
public partial class MiniPlayerWindow : Window
{
    private readonly MainWindow _main;
    private readonly LayoutTransformControl _zoomHost;

    public MiniPlayerWindow() : this(null!)
    {
    }

    public MiniPlayerWindow(MainWindow main)
    {
        _main = main;
        AvaloniaXamlLoader.Load(this);
        _zoomHost = this.FindControl<LayoutTransformControl>("ZoomHost")!;
        Title = Services.TryCopy.Title;
        LinuxTitleBar.Attach(this);
        Playback.TaskbarButtons.Attach(this, (main?.DataContext as ViewModels.ShellViewModel)?.Player);
        if (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaChromeHints = OperatingSystem.IsMacOS() ? ExtendClientAreaChromeHints.PreferSystemChrome : ExtendClientAreaChromeHints.NoChrome;
            ExtendClientAreaTitleBarHeightHint = OperatingSystem.IsMacOS() ? 44 : -1;
        }
        // Zoom: 320×456 times the app's zoom, or the largest step its own screen holds.
        ApplyZoom();
        Zoom.Shared.PropertyChanged += OnZoom;
        Closed += (_, _) => Zoom.Shared.PropertyChanged -= OnZoom;
        PositionChanged += (_, _) => ApplyZoom();
        ScalingChanged += (_, _) => ApplyZoom();
        Opened += (_, _) => ApplyZoom();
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

    /// <summary>The mini player at 100 %.</summary>
    public static readonly Avalonia.Size Layout = new(320, 456);

    private void OnZoom(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Zoom.Value)) ApplyZoom();
    }

    /// <summary>The zoom this window shows: the app's, at most what the work area of its screen holds.</summary>
    public double ShownZoom { get; private set; } = 1;

    private void ApplyZoom()
    {
        var zoom = Zoom.Shared.Value;
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
        {
            var area = screen.WorkingArea.ToRect(screen.Scaling).Size;
            var frame = FrameSize is { } f && IsVisible ? f - ClientSize : default;
            var room = new Avalonia.Size(Math.Max(0, area.Width - frame.Width), Math.Max(0, area.Height - frame.Height));
            zoom = Math.Min(zoom, ViewModels.ShellViewModel.LargestZoom(room, Layout));
        }
        if (zoom == ShownZoom && _zoomHost.LayoutTransform is not null) return;
        ShownZoom = zoom;
        _zoomHost.LayoutTransform = new Avalonia.Media.ScaleTransform(zoom, zoom);
        Width = Layout.Width * zoom;
        Height = Layout.Height * zoom;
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
