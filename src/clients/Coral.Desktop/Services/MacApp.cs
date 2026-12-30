using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Platform;

namespace Coral.Desktop.Services;

/// <summary>
/// The few things Avalonia has no API for on macOS. Called from the UI (main) thread. On other systems every call does
/// nothing.
/// </summary>
internal static class MacApp
{
    /// <summary>
    /// The standard About window: the icon and name from Info.plist, and the full version. Info.plist's numbers can't
    /// have the "-beta.2" of a beta. The empty Version leaves out the build number in brackets.
    /// </summary>
    public static void ShowAbout(string version)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var options = ObjCObject.Class("NSMutableDictionary").Get("dictionary");
        options.Call("setObject:forKey:", ObjCObject.Text(version), ObjCObject.Text("ApplicationVersion"));
        options.Call("setObject:forKey:", ObjCObject.Text(""), ObjCObject.Text("Version"));
        Application.Call("orderFrontStandardAboutPanelWithOptions:", options);
    }

    public static void BringAllToFront()
    {
        if (!OperatingSystem.IsMacOS()) return;
        Application.Call("arrangeInFront:", ObjCObject.Nil);
    }

    /// <summary>View has its own Enter Full Screen: AppKit adds a second one to a menu with that title unless told not to.</summary>
    public static void KeepOwnFullScreenItem()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var settings = ObjCObject.Class("NSUserDefaults").Get("standardUserDefaults");
        settings.Call("setBool:forKey:", false, ObjCObject.Text("NSFullScreenMenuItemEverywhere"));
    }

    /// <summary>
    /// As the green button. Not through Window.WindowState: set there, Avalonia doesn't hear when leaving full screen
    /// has finished, and leaves the title bar opaque (WindowImpl.mm, WindowStateChanged).
    /// </summary>
    public static void ToggleFullScreen(Window window)
    {
        if (OperatingSystem.IsMacOS() && window.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle)
        {
            new ObjCObject(handle.NSWindow).Call("toggleFullScreen:", ObjCObject.Nil);
            return;
        }
        window.WindowState = window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
    }

    // NSVisualEffectView.h
    private const int NSVisualEffectBlendingModeBehindWindow = 0;
    private const int NSVisualEffectMaterialSidebar = 7;
    private const int NSVisualEffectStateActive = 1;

    /// <summary>
    /// The blur behind the window follows the light or dark theme, and looks the same with and without focus. Avalonia
    /// always gives it the old light material, and leaves it to turn a flat grey without focus (AutoFitContentView.mm).
    /// </summary>
    public static void UseSidebarBlur(Window window)
    {
        if (!OperatingSystem.IsMacOS() || window.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle handle) return;
        var views = new ObjCObject(handle.NSWindow).Get("contentView").Get("subviews");
        for (var i = 0; i < views.GetNumber("count"); i++)
        {
            var view = views.Get("objectAtIndex:", i);
            if (view.Get("class") != ObjCObject.Class("NSVisualEffectView")
                || view.GetNumber("blendingMode") != NSVisualEffectBlendingModeBehindWindow) continue;
            view.Call("setMaterial:", NSVisualEffectMaterialSidebar);
            view.Call("setState:", NSVisualEffectStateActive);
        }
    }

    /// <summary>
    /// Every window says its colours are sRGB. Avalonia doesn't, and then macOS shows them unconverted:
    /// too strong on a screen with more colours than sRGB.
    /// </summary>
    public static void UseSrgb()
    {
        if (!OperatingSystem.IsMacOS()) return;
        // Applied before a window first shows
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<TopLevel>((top, _) =>
        {
            if (top.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle)
                new ObjCObject(handle.NSWindow).Call("setColorSpace:", ObjCObject.Class("NSColorSpace").Get("sRGBColorSpace"));
        });
    }

    /// <summary>The menu bar with all of Coral's menus. Avalonia's window keeps it alive.</summary>
    private static ObjCObject _fullBar;

    /// <summary>A window with the menu bar just became active, so the bar is the full one: remember it.</summary>
    public static void RememberMenuBar()
    {
        if (!OperatingSystem.IsMacOS()) return;
        _fullBar = Application.Get("mainMenu");
    }

    /// <summary>
    /// With no active window Avalonia leaves only the app menu in the bar (AvnWindow.mm, showAppMenuOnly). A Mac app keeps
    /// all its menus then, and Window › Coral is the way back to a closed window. Not while a system panel (a folder
    /// picker) is active: its own keys must reach it.
    /// </summary>
    public static void KeepMenuBar()
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (_fullBar.IsNil || !Application.Get("keyWindow").IsNil) return;
        var shown = Application.Get("mainMenu");
        if (shown == _fullBar || shown.GetNumber("numberOfItems") == 0) return;

        // The Coral menu can be in one bar at a time: move it to the full bar, first, as Avalonia's
        // showWindowMenuWithAppMenu does. Retained on the way, as neither bar holds it then.
        var coralMenu = shown.Get("itemAtIndex:", 0);
        coralMenu.Call("retain");
        shown.Call("removeItem:", coralMenu);
        _fullBar.Call("insertItem:atIndex:", coralMenu, 0);
        coralMenu.Call("release");
        // Avalonia's own note that this bar has the Coral menu, so it counts the items after it from 1.
        _fullBar.Call("setHasGlobalMenuItem:", true);
        Application.Call("setMainMenu:", _fullBar);
    }

    /// <summary>Ends the process without the native libraries' own clean-up, so call it when everything is stopped and saved.</summary>
    public static void EndProcess(int exitCode)
    {
        if (!OperatingSystem.IsMacOS()) return;
        LibSystem.ExitNow(exitCode);
    }

    private static ObjCObject Application => ObjCObject.Class("NSApplication").Get("sharedApplication");
}
