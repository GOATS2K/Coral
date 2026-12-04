using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The main window's chrome (design/web/README.md "Avalonia desktop"): the client area extends under the title bar.
/// macOS keeps the traffic lights (52px of the sidebar) with native AcrylicBlur behind the sidebar; Windows 11 gets
/// Mica behind the sidebar and our own 46×32 caption buttons; Linux, or no blur, gets a solid sidebar.
/// </summary>
public partial class MainWindow : Window
{
    private MiniPlayerWindow? _mini;

    public MainWindow()
    {
        InitializeComponent();
        ConfigureChrome();
        // Picking a sort order closes the menu.
        if (SortButton.Flyout is Flyout { Content: Control menu } sortMenu)
            menu.AddHandler(Button.ClickEvent, (_, _) => sortMenu.Hide());
        Scroller.ScrollChanged += (_, _) => UpdateTopBar();
        DragArea.PointerPressed += BeginDrag;
        TopBar.PointerPressed += BeginDrag;
        Brand.PointerPressed += BeginDrag;
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (_, _) => Close();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is ShellViewModel shell)
                shell.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(ShellViewModel.CurrentPage)) Scroller.Offset = default;
                };
        };
    }

    private void ConfigureChrome()
    {
        if (OperatingSystem.IsMacOS())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.PreferSystemChrome;
            ExtendClientAreaTitleBarHeightHint = 52;
            TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.None];
            SidebarPanel.Margin = new Thickness(12, 52, 12, 16);
        }
        else if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaChromeHints = ExtendClientAreaChromeHints.NoChrome;
            ExtendClientAreaTitleBarHeightHint = -1;
            TransparencyLevelHint = [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None];
            SidebarPanel.Margin = new Thickness(12, 44, 12, 16);
            CaptionButtons.IsVisible = true;
        }
        else
        {
            SidebarPanel.Margin = new Thickness(12, 20, 12, 16);
        }
        Background = Avalonia.Media.Brushes.Transparent;
        ActualThemeVariantChanged += (_, _) => UpdateSidebar();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == ActualTransparencyLevelProperty) UpdateSidebar();
        };
        UpdateSidebar();
    }

    /// <summary>The sidebar's tint over the native blur, or the solid sidebar when there is no blur.</summary>
    private void UpdateSidebar()
    {
        var level = ActualTransparencyLevel;
        var key = level == WindowTransparencyLevel.AcrylicBlur ? "SidebarMac"
            : level == WindowTransparencyLevel.Mica ? "SidebarWindows"
            : "SidebarSolid";
        Sidebar[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key);
        // No blur: the window itself must be opaque.
        if (key == "SidebarSolid") this[!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Ground");
    }

    /// <summary>The top bar is transparent at rest and frosted with a hairline once content scrolls under it.</summary>
    private void UpdateTopBar()
    {
        var scrolled = Scroller.Offset.Y > 2;
        if (scrolled) TopBar[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Glass");
        else TopBar.Background = Avalonia.Media.Brushes.Transparent;
        TopBar.BorderThickness = new Thickness(0, 0, 0, scrolled ? 1 : 0);
    }

    private void BeginDrag(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not (Panel or Border or StackPanel or TextBlock or Image)) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2 && OperatingSystem.IsWindows())
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        BeginMoveDrag(e);
    }

    /// <summary>The player bar's "Open mini player": hides this window and shows the 320×440 mini player.</summary>
    public void OpenMiniPlayer()
    {
        if (DataContext is not ShellViewModel shell || shell.Player.Current is null) return;
        _mini ??= new MiniPlayerWindow(this) { DataContext = shell.NowPlaying };
        _mini.Show();
        Hide();
    }

    /// <summary>The mini player's expand circle: back to the full window.</summary>
    public void CloseMiniPlayer()
    {
        _mini?.Hide();
        Show();
        Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        _mini?.Close();
        base.OnClosed(e);
    }
}
