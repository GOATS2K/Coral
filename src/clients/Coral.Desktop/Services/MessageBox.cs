using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Coral.Desktop.Services;

/// <summary>
/// The system's own message box, for when Coral has no window. It waits until the user closes it. Linux has none of its
/// own: GNOME's zenity or KDE's kdialog shows it when one is installed.
/// </summary>
internal static partial class MessageBox
{
    /// <summary>For tests: replaces the box (its title and text in, whether it showed out).</summary>
    internal static Func<string, string, bool>? Override { get; set; }

    /// <returns>Whether the user saw it. The caller has it in the log either way.</returns>
    public static bool Show(string title, string text)
    {
        try
        {
            if (Override is { } fake) return fake(title, text);
            if (OperatingSystem.IsWindows()) return MessageBoxW(IntPtr.Zero, text, title, MB_ICONERROR | MB_SETFOREGROUND) != 0;
            if (OperatingSystem.IsMacOS()) return ShowOnMac(title, text);
            return OperatingSystem.IsLinux() && ShowOnLinux(title, text);
        }
        catch (Exception e)
        {
            Guard.Log("couldn't show a message box", e);
            return false;
        }
    }

    // winuser.h
    private const uint MB_ICONERROR = 0x10, MB_SETFOREGROUND = 0x10000;

    // int MessageBoxW(HWND hWnd, LPCWSTR lpText, LPCWSTR lpCaption, UINT uType)
    [SupportedOSPlatform("windows")]
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    // CFUserNotification.h
    private const nuint kCFUserNotificationStopAlertLevel = 0;

    /// <summary>It needs no NSApplication, which may be what failed. A nil button is the system's "OK".</summary>
    private static bool ShowOnMac(string title, string text) =>
        CFUserNotificationDisplayAlert(0, kCFUserNotificationStopAlertLevel, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
            ObjCObject.Text(title).Handle, ObjCObject.Text(text).Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out _) == 0;

    // SInt32 CFUserNotificationDisplayAlert(CFTimeInterval timeout, CFOptionFlags flags, CFURLRef iconURL, CFURLRef soundURL,
    //     CFURLRef localizationURL, CFStringRef alertHeader, CFStringRef alertMessage, CFStringRef defaultButtonTitle,
    //     CFStringRef alternateButtonTitle, CFStringRef otherButtonTitle, CFOptionFlags *responseFlags)
    [LibraryImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static partial int CFUserNotificationDisplayAlert(double timeout, nuint flags, IntPtr iconURL, IntPtr soundURL,
        IntPtr localizationURL, IntPtr alertHeader, IntPtr alertMessage, IntPtr defaultButtonTitle,
        IntPtr alternateButtonTitle, IntPtr otherButtonTitle, out nuint responseFlags);

    private static bool ShowOnLinux(string title, string text)
    {
        // Without a display both programs fail, with the exit code of a box the user closed.
        if (Environment.GetEnvironmentVariable("DISPLAY") is not { Length: > 0 } && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is not { Length: > 0 }) return false;
        ProcessStartInfo? box = CrashRecords.OnPath("zenity") ? new("zenity", ["--error", "--no-markup", $"--title={title}", $"--text={text}"])
            : CrashRecords.OnPath("kdialog") ? new("kdialog", ["--title", title, "--error", text])
            : null;
        if (box is null) return false;
        using var process = Process.Start(box);
        process?.WaitForExit();
        return process is not null;
    }
}
