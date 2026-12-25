using System.Runtime.InteropServices;
using System.Text;

namespace Coral.Desktop.Views;

/// <summary>
/// A connection to the X server, for what Avalonia has no API for: text properties on a window. Avalonia keeps its own
/// connection to itself. Disposing sends what is still waiting.
/// </summary>
internal sealed partial class X11Connection : IDisposable
{
    private readonly IntPtr _display;

    private X11Connection(IntPtr display) => _display = display;

    /// <summary>The user's own X server ($DISPLAY); null when there is none.</summary>
    public static X11Connection? Open()
    {
        var display = XOpenDisplay(null);
        return display == IntPtr.Zero ? null : new X11Connection(display);
    }

    /// <summary>Sets a text property on a window, or removes it when <paramref name="text"/> is null.</summary>
    public void SetText(IntPtr window, string property, string? text)
    {
        if (text is null)
        {
            // Can't fail: an int from X11, no task.
            _ = XDeleteProperty(_display, window, Atom(property));
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(text);
        // Can't fail: an int from X11, no task.
        _ = XChangeProperty(_display, window, Atom(property), Atom("UTF8_STRING"), FormatBytes, PropModeReplace, bytes, bytes.Length);
    }

    // Can't fail: an int from X11, no task.
    public void Dispose() => _ = XCloseDisplay(_display);

    /// <summary>X's number for a name.</summary>
    private IntPtr Atom(string name) => XInternAtom(_display, name, onlyIfExists: false);

    // X11/X.h
    private const int PropModeReplace = 0;

    /// <summary>XChangeProperty's format: the data is a list of 8-bit values. X11's headers have no name for it.</summary>
    private const int FormatBytes = 8;

    // X11/Xlib.h
    private const string LibX11 = "libX11.so.6";

    [LibraryImport(LibX11, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr XOpenDisplay(string? displayName);

    [LibraryImport(LibX11)]
    private static partial int XCloseDisplay(IntPtr display);

    [LibraryImport(LibX11, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr XInternAtom(IntPtr display, string atomName, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport(LibX11)]
    private static partial int XDeleteProperty(IntPtr display, IntPtr window, IntPtr property);

    [LibraryImport(LibX11)]
    private static partial int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode, byte[] data, int count);
}
