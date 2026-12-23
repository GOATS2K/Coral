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
        var (ui, window) = await Open(1440, 900);
        try
        {
            window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
            Pump();
            Assert.Equal(1.1, ui.Shell.ShownZoom);
            window.KeyPressQwerty(PhysicalKey.NumPadAdd, RawInputModifiers.Control);
            Pump();
            Assert.Equal(1.25, ui.Shell.ShownZoom);
            window.FindControl<TextBox>("Search")!.Focus();
            window.KeyPressQwerty(PhysicalKey.Minus, RawInputModifiers.Control);
            Pump();
            Assert.Equal(1.1, ui.Shell.ShownZoom);
            Assert.Equal("", ui.Shell.SearchText ?? "");
            window.KeyPressQwerty(PhysicalKey.Digit0, RawInputModifiers.Control);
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
}
