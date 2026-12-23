using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Coral.Desktop.Services;

/// <summary>
/// The few things Avalonia has no API for on macOS, called on NSApplication and NSWindow from the UI (main) thread.
/// On other systems every call does nothing.
/// </summary>
internal static partial class MacApp
{
    /// <summary>
    /// The standard About window: the icon and name from Info.plist, and the full version. Info.plist's numbers can't
    /// have the "-beta.2" of a beta. The empty Version leaves out the build number in brackets.
    /// </summary>
    public static void ShowAbout(string version) => OnApp(app =>
    {
        var options = Send(objc_getClass("NSMutableDictionary"), Sel("dictionary"));
        SendPair(options, Sel("setObject:forKey:"), Text(version), Text("ApplicationVersion"));
        SendPair(options, Sel("setObject:forKey:"), Text(""), Text("Version"));
        Send(app, Sel("orderFrontStandardAboutPanelWithOptions:"), options);
    });

    public static void BringAllToFront() => OnApp(app => Send(app, Sel("arrangeInFront:"), IntPtr.Zero));

    /// <summary>View has its own Enter Full Screen: AppKit adds a second one to a menu with that title unless told not to.</summary>
    public static void KeepOwnFullScreenItem() => OnApp(_ =>
    {
        var defaults = Send(objc_getClass("NSUserDefaults"), Sel("standardUserDefaults"));
        SendBoolFor(defaults, Sel("setBool:forKey:"), 0, Text("NSFullScreenMenuItemEverywhere"));
    });

    /// <summary>
    /// As the green button. Not through Window.WindowState: set there, Avalonia doesn't hear when leaving full screen
    /// has finished, and leaves the title bar opaque (WindowImpl.mm, WindowStateChanged).
    /// </summary>
    public static void ToggleFullScreen(Window window)
    {
        if (OperatingSystem.IsMacOS() && window.TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle)
        {
            Send(handle.NSWindow, Sel("toggleFullScreen:"), IntPtr.Zero);
            return;
        }
        window.WindowState = window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
    }

    private static IntPtr _fullMenu;

    /// <summary>A window with the menu bar just became active, so the bar is the full one: remember it.</summary>
    public static void RememberMenuBar() => OnApp(app => _fullMenu = Send(app, Sel("mainMenu")));

    /// <summary>
    /// With no active window Avalonia leaves only the app menu in the bar (AvnWindow.mm, showAppMenuOnly). A Mac app keeps
    /// all its menus then, and Window › Coral is the way back to a closed window. Not while a system panel (a folder
    /// picker) is active: its own keys must reach it.
    /// </summary>
    public static void KeepMenuBar() => OnApp(app =>
    {
        if (_fullMenu == IntPtr.Zero || Send(app, Sel("keyWindow")) != IntPtr.Zero) return;
        var shown = Send(app, Sel("mainMenu"));
        if (shown == _fullMenu || shown == IntPtr.Zero || Send(shown, Sel("numberOfItems")) == IntPtr.Zero) return;
        // The app menu's item lives in one bar at a time: move it over, first in the bar, as showWindowMenuWithAppMenu does.
        var appItem = SendIndex(shown, Sel("itemAtIndex:"), 0);
        Send(appItem, Sel("retain"));
        Send(shown, Sel("removeItem:"), appItem);
        SendAt(_fullMenu, Sel("insertItem:atIndex:"), appItem, 0);
        Send(appItem, Sel("release"));
        SendBool(_fullMenu, Sel("setHasGlobalMenuItem:"), 1);
        Send(app, Sel("setMainMenu:"), _fullMenu);
    });

    /// <summary>Ends the process at once: no destructors and no exit handlers, so call it when everything is saved.</summary>
    public static void EndProcess(int exitCode)
    {
        if (OperatingSystem.IsMacOS()) _exit(exitCode);
    }

    [LibraryImport("/usr/lib/libSystem.B.dylib")]
    private static partial void _exit(int exitCode);

    private static void OnApp(Action<IntPtr> action)
    {
        if (!OperatingSystem.IsMacOS()) return;
        action(Send(objc_getClass("NSApplication"), Sel("sharedApplication")));
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    private static IntPtr Sel(string name) => sel_registerName(name);

    private static IntPtr Text(string s) => SendText(objc_getClass("NSString"), Sel("stringWithUTF8String:"), s);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendPair(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendIndex(IntPtr receiver, IntPtr selector, nint index);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendAt(IntPtr receiver, IntPtr selector, IntPtr argument, nint index);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendBool(IntPtr receiver, IntPtr selector, byte value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendBoolFor(IntPtr receiver, IntPtr selector, byte value, IntPtr key);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr SendText(IntPtr receiver, IntPtr selector, string text);
}
