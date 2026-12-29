using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Zoom in the real main window (headless; its one screen is 1920×1280, so it holds 200 %): the layout mode, the
/// window's minimum, the keys, menus and clicks.
/// </summary>
[Collection(nameof(Snapshots))]
public class ZoomViewTests
{
    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static async Task<(ViewShell Ui, MainWindow Window)> Open(int width, int height, double? zoom = null)
    {
        var prefs = new PreferencesStore(Path.Combine(TestTemp.Root, "coral-zoom-view", Guid.NewGuid().ToString("N")));
        prefs.Save(new Preferences(Zoom: zoom));
        var ui = await ViewShell.Create(name: "zoom-view", preferences: prefs);
        var window = ui.Window(width, height);
        Pump();
        return (ui, window);
    }

    private static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetName(c) == name && c.IsEffectivelyVisible);

    [AvaloniaFact]
    public async Task At150A1200WideWindowGetsTheRail()
    {
        var (ui, window) = await Open(1200, 900);
        try
        {
            Assert.False(ui.Shell.Tablet);
            Assert.Equal(1, Zoom.Shared.Value);
            ui.Shell.ZoomIn();
            ui.Shell.ZoomIn();
            ui.Shell.ZoomIn();
            Pump();
            Assert.Equal(1.5, Zoom.Shared.Value);
            Assert.True(ui.Shell.Tablet);
            ui.Shell.ResetZoom();
            Pump();
            Assert.False(ui.Shell.Tablet);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheWindowGrowsSoTheLayoutStays768By640()
    {
        var (ui, window) = await Open(800, 660);
        try
        {
            ui.Shell.ZoomIn();
            ui.Shell.ZoomIn();
            ui.Shell.ZoomIn();
            Pump();
            Assert.Equal(1152, window.MinWidth);
            Assert.Equal(960, window.MinHeight);
            Assert.True(window.ClientSize.Width >= 1152 && window.ClientSize.Height >= 960, $"{window.ClientSize}");
            var frame = window.GetVisualDescendants().OfType<Avalonia.Controls.Grid>().First(g => g.Name == "Frame");
            Assert.True(frame.Bounds.Width >= 768 && frame.Bounds.Height >= 640, $"{frame.Bounds}");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ASavedZoomOpensAtItsMinimum()
    {
        var (ui, window) = await Open(1440, 900, zoom: 2);
        try
        {
            Assert.Equal(2, ui.Shell.MaxZoom);
            Assert.Equal(2, Zoom.Shared.Value);
            Assert.Equal(1536, window.MinWidth);
            Assert.Equal(1280, window.MinHeight);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheKeysZoomAlsoWhileTyping()
    {
        var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        var (ui, window) = await Open(1440, 900);
        try
        {
            window.KeyPressQwerty(PhysicalKey.Equal, command);
            Pump();
            Assert.Equal(1.1, ui.Shell.ShownZoom);
            window.KeyPressQwerty(PhysicalKey.NumPadAdd, command);
            Pump();
            Assert.Equal(1.25, ui.Shell.ShownZoom);
            window.FindControl<TextBox>("Search")!.Focus();
            window.KeyPressQwerty(PhysicalKey.Minus, command);
            Pump();
            Assert.Equal(1.1, ui.Shell.ShownZoom);
            Assert.Equal("", ui.Shell.SearchText ?? "");
            window.KeyPressQwerty(PhysicalKey.Digit0, command);
            Pump();
            Assert.Equal(1, ui.Shell.ShownZoom);
            Assert.Equal("100 %", ui.Shell.Toast?.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MenusZoomAndHangUnderTheirAnchor()
    {
        var (ui, window) = await Open(1440, 900, zoom: 1.5);
        try
        {
            var back = Named<Button>(window, "Back");
            var menu = MenuHost.Show(back, [new MenuEntry("Play next", Icons.PlayNext, () => { }), new MenuEntry("Add to queue", Icons.AddToQueue, () => { })], atPointer: false, underStart: true);
            Pump();
            var room = MenuHost.ShadowRoom;
            var panelLeft = menu.TranslatePoint(new Point(room.Left, room.Top), window)!.Value;
            var panelRight = menu.TranslatePoint(new Point(menu.Bounds.Width - room.Right, room.Top), window)!.Value;
            var anchorBottomLeft = back.TranslatePoint(new Point(0, back.Bounds.Height), window)!.Value;
            Assert.Equal(248 * 1.5, panelRight.X - panelLeft.X, 1);
            Assert.Equal(anchorBottomLeft.X, panelLeft.X, 1);
            Assert.Equal(anchorBottomLeft.Y + 4 * 1.5, panelLeft.Y, 1);
            // Zoomed while open: the menu follows.
            ui.Shell.ZoomIn();
            Pump();
            var wider = menu.TranslatePoint(new Point(menu.Bounds.Width - room.Right, room.Top), window)!.Value.X
                - menu.TranslatePoint(new Point(room.Left, room.Top), window)!.Value.X;
            Assert.Equal(248 * 1.75, wider, 1);
            menu.Close();
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>How much larger than its layout a control is drawn in the window.</summary>
    private static double DrawnScale(Control c, Visual window) =>
        (c.TranslatePoint(new Point(c.Bounds.Width, 0), window)!.Value.X - c.TranslatePoint(default, window)!.Value.X) / c.Bounds.Width;

    [AvaloniaFact]
    public async Task SubmenusAndTooltipsZoom()
    {
        var (_, window) = await Open(1440, 900, zoom: 1.25);
        try
        {
            var back = Named<Button>(window, "Back");
            var menu = MenuHost.Show(back, [new MenuEntry("Go to artist", Icons.Person) { Children = [new MenuEntry("One", Icons.Person, () => { })] }],
                atPointer: false, underStart: true);
            Pump();
            var item = menu.GetLogicalDescendants().OfType<MenuItem>().First();
            item.IsSubMenuOpen = true;
            Pump();
            var sub = item.GetLogicalDescendants().OfType<MenuItem>().First(m => (string?)m.Header == "One");
            Assert.Equal(1.25, DrawnScale(sub, window), 2);
            menu.Close();

            ToolTip.SetIsOpen(back, true);
            Pump();
            var tip = Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(window)!.GetVisualDescendants().OfType<ToolTip>().Single();
            Assert.Equal(1.25, DrawnScale(tip, window), 2);
            ToolTip.SetIsOpen(back, false);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ClicksHitTheZoomedButton()
    {
        var (ui, window) = await Open(1440, 900, zoom: 1.75);
        try
        {
            ui.Shell.GoSettingsCommand.Execute(null);
            Pump();
            Assert.IsNotType<HomePageViewModel>(ui.Shell.CurrentPage);
            var home = Named<Button>(window, "Home");
            var centre = home.TranslatePoint(new Point(home.Bounds.Width / 2, home.Bounds.Height / 2), window)!.Value;
            window.MouseDown(centre, MouseButton.Left);
            window.MouseUp(centre, MouseButton.Left);
            Pump();
            Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AMaximisedWindowKeepsItsSizeAndZoomStopsAtWhatFits()
    {
        var (ui, window) = await Open(1440, 900);
        try
        {
            window.WindowState = WindowState.Maximized;
            Pump();
            var size = window.ClientSize;
            var fits = ShellViewModel.LargestZoom(size);
            Assert.True(fits < 2, $"{size}");
            for (var i = 0; i < 8; i++) ui.Shell.ZoomIn();
            Pump();
            Assert.Equal(fits, ui.Shell.ShownZoom);
            Assert.Equal(size, window.ClientSize);
            Assert.Equal(WindowState.Maximized, window.WindowState);
            Assert.EndsWith("That is the most this screen can hold.", ui.Shell.Toast!.Text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AWindowSavedAtAHundredOpensAtTwoHundredOnItsScreen()
    {
        // The headless screen is 1920×1280 at (0, 0). Saved at 100 %: 1000×700 near the bottom right.
        var prefs = new PreferencesStore(Path.Combine(TestTemp.Root, "coral-zoom-view", Guid.NewGuid().ToString("N")));
        prefs.Save(new Preferences(Zoom: 2, Window: new WindowPlace(800, 500, 1000, 700)));
        var ui = await ViewShell.Create(name: "zoom-view", preferences: prefs);
        var window = new MainWindow { DataContext = ui.Shell };
        window.Show();
        Pump();
        try
        {
            Assert.Equal(2, ui.Shell.ShownZoom);
            Assert.Equal(new Size(1536, 1280), window.ClientSize);
            Assert.InRange(window.Position.X, 0, 1920 - 1536);
            Assert.Equal(0, window.Position.Y);
            var frame = window.GetVisualDescendants().OfType<Avalonia.Controls.Grid>().First(g => g.Name == "Frame");
            Assert.Equal(new Size(768, 640), frame.Bounds.Size);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheMiniPlayerIsItsSizeTimesTheZoom()
    {
        var (ui, window) = await Open(1440, 900, zoom: 1.5);
        var mini = new MiniPlayerWindow(window) { DataContext = ui.Shell.NowPlaying };
        try
        {
            mini.Show();
            Pump();
            Assert.Equal(1.5, mini.ShownZoom);
            Assert.Equal(new Size(480, 684), mini.ClientSize);
            ui.Shell.ResetZoom();
            Pump();
            Assert.Equal(new Size(320, 456), mini.ClientSize);
            // Its own keys don't zoom: it has no toast to show the step.
            mini.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
            Pump();
            Assert.Equal(1, ui.Shell.ShownZoom);
        }
        finally
        {
            mini.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task WindowsTakesTheMaximiseButtonForItsSnapLayouts()
    {
        Chrome.ForceWindows = true;
        try
        {
            var (_, window) = await Open(1440, 900, zoom: 2);
            try
            {
                var maximize = window.FindControl<Button>("MaximizeButton")!;
                var icon = maximize.GetVisualDescendants().OfType<Coral.Desktop.Views.Controls.Icon>().Single();
                Assert.Equal(Win32Properties.Win32HitTestValue.MaxButton, Win32Properties.GetNonClientHitTestResult(icon));
                Assert.Equal(Win32Properties.Win32HitTestValue.Client, Win32Properties.GetNonClientHitTestResult(window.FindControl<Button>("CloseButton")!));
                // Zoomed, the system finds it where it is drawn.
                var centre = maximize.TranslatePoint(new Point(maximize.Bounds.Width / 2, maximize.Bounds.Height / 2), window)!.Value;
                Assert.Same(maximize, window.GetVisualAt(centre)?.FindAncestorOfType<Button>(includeSelf: true));
                Assert.Equal(46 * 2, maximize.Bounds.Width * 2, 1);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Chrome.ForceWindows = false;
        }
    }

    [AvaloniaFact]
    public async Task ACardAsksForMediumUpTo110AndOriginalAtTwoHundred()
    {
        var (ui, window) = await Open(1440, 900);
        try
        {
            // A Home card's size; its page gives the Medium picture. Nothing answers on port 9.
            var cover = new Coral.Desktop.Views.Controls.Cover { Width = 169, Height = 169, Source = new Uri("http://127.0.0.1:9/api/artwork/1?size=Medium") };
            var host = window.GetVisualDescendants().OfType<Panel>().First(c => c.Name == "ContentArea");
            host.Children.Add(cover);
            Pump();
            Assert.Equal("http://127.0.0.1:9/api/artwork/1?size=Medium", cover.Requested.Single().ToString());
            ui.Shell.ZoomIn();
            Pump();
            Assert.Equal("http://127.0.0.1:9/api/artwork/1?size=Medium", cover.Requested.Single().ToString());
            for (var i = 0; i < 4; i++) ui.Shell.ZoomIn();
            Pump();
            Assert.Equal(2, Zoom.Shared.Value);
            Assert.Equal("http://127.0.0.1:9/api/artwork/1?size=Original", cover.Requested.Single().ToString());
            host.Children.Remove(cover);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AVolumeDragFollowsThePointerWhenZoomed()
    {
        var engine = new FakeEngine();
        var prefs = new PreferencesStore(Path.Combine(TestTemp.Root, "coral-zoom-view", Guid.NewGuid().ToString("N")));
        prefs.Save(new Preferences(Zoom: 1.5));
        var ui = await ViewShell.Create(engine: engine, name: "zoom-view", preferences: prefs);
        var window = ui.Window();
        window.Width = 1800; // 1200 at this zoom: wide enough for the slider in the player bar
        try
        {
            ui.Shell.Play([Make.Track("Need U", seconds: 200)], 0, null);
            Pump();
            Assert.Equal(1.5, Zoom.Shared.Value);
            var volume = window.GetVisualDescendants().OfType<Coral.Desktop.Views.Controls.Bar>().Single(b => b.Name == "VolumeSlider");
            Point At(double share) => volume.TranslatePoint(new Point(volume.Bounds.Width * share, volume.Bounds.Height / 2), window)!.Value;
            window.MouseMove(At(0.9));
            window.MouseDown(At(0.9), MouseButton.Left);
            Pump();
            Assert.Equal(90, ui.Player.Volume, 0.5);
            window.MouseMove(At(0.2));
            Pump();
            Assert.Equal(20, ui.Player.Volume, 0.5);
            window.MouseUp(At(0.2), MouseButton.Left);
            Pump();
            Assert.Equal(20, ui.Player.Volume, 0.5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AWindowNearTheBottomRightGrowsAndStaysOnItsScreen()
    {
        // The headless screen is 1920×1280 at (0, 0). 800×660 with its bottom right 20 px inside the corner.
        var (ui, window) = await Open(800, 660);
        try
        {
            window.Position = new PixelPoint(1920 - 820, 1280 - 680);
            Pump();
            ui.Shell.ZoomIn();
            ui.Shell.ZoomIn();
            ui.Shell.ZoomIn();
            Pump();
            Assert.Equal(1.5, ui.Shell.ShownZoom);
            Assert.Equal(new Size(1152, 960), window.ClientSize);
            // Headless windows take a new size at once; a real one later, which the second check after the resize covers.
            Assert.Equal(new PixelPoint(1920 - 1152, 1280 - 960), window.Position);
            var frame = window.FrameSize ?? window.ClientSize;
            Assert.True(window.Position.X >= 0 && window.Position.X + frame.Width <= 1920, $"x {window.Position.X}, {frame}");
            Assert.True(window.Position.Y >= 0 && window.Position.Y + frame.Height <= 1280, $"y {window.Position.Y}, {frame}");
        }
        finally
        {
            window.Close();
        }
    }
}
