using System.Runtime.InteropServices;
using Avalonia.Animation.Easings;

namespace Coral.Desktop.Theme;

/// <summary>Track-change timing and the OS's reduced-motion setting.</summary>
public static partial class Motion
{
    public static readonly TimeSpan CoverFade = TimeSpan.FromMilliseconds(240);
    public static readonly TimeSpan TextOut = TimeSpan.FromMilliseconds(120);
    public static readonly TimeSpan TextIn = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan Colours = TimeSpan.FromMilliseconds(400);

    /// <summary>CSS ease-out and ease-in-out.</summary>
    public static readonly Easing EaseOut = new SplineEasing(0, 0, 0.58, 1);
    public static readonly Easing EaseInOut = new SplineEasing(0.42, 0, 0.58, 1);

    /// <summary>Tests set this; null asks the OS.</summary>
    public static bool? Override { get; set; }

    /// <summary>
    /// True when the OS asks for less motion: macOS "Reduce motion", Windows "Show animations" off.
    /// Linux has no common setting, so it animates.
    /// </summary>
    public static bool Reduced => Override ?? (OperatingSystem.IsMacOS() ? MacReduced() : OperatingSystem.IsWindows() && WindowsReduced());

    private static bool MacReduced()
    {
        try
        {
            var workspace = Send(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
            return workspace != IntPtr.Zero && SendBool(workspace, sel_registerName("accessibilityDisplayShouldReduceMotion")) != 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not a failure: this system has no such setting.
            return false;
        }
    }

    private static bool WindowsReduced()
    {
        try
        {
            const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
            var on = 1;
            return SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref on, 0) && on == 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not a failure: this system has no such setting.
            return false;
        }
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    /// <summary>BOOL comes back in the low byte on both arm64 and x64.</summary>
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial byte SendBool(IntPtr receiver, IntPtr selector);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
}
