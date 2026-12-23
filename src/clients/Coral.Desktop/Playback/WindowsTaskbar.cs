using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Win32;

namespace Coral.Desktop.Playback;

/// <summary>
/// One window's thumbnail toolbar (ITaskbarList3), and the window messages that go with it. The pictures are Coral's
/// own glyphs, light on a dark taskbar and dark on a light one.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsTaskbar : ITaskbar
{
    private const uint WmSettingChange = 0x001A, WmCommand = 0x0111, WmDpiChanged = 0x02E0;
    private const int ThbnClicked = 0x1800;
    private const uint ThbIcon = 2, ThbTooltip = 4, ThbFlags = 8;
    private const uint ThbfDisabled = 1;
    private const int SmCxIcon = 11;

    private readonly IntPtr _hwnd;
    private IntPtr _list;
    private List<IntPtr> _icons = [];

    public WindowsTaskbar(IntPtr hwnd)
    {
        _hwnd = hwnd;
        var clsid = new Guid("56FDF344-FD6D-11d0-958A-006097C9A090");
        var iid = new Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf");
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, IntPtr.Zero, 1, iid, out _list));
        Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(3))(_list)); // HrInit
    }

    /// <summary>The window's messages: a new taskbar button, a click, and what changes the pictures.</summary>
    public void Listen(Window window, TaskbarButtons buttons)
    {
        var created = RegisterWindowMessage("TaskbarButtonCreated");
        // Posted, so nothing calls Explorer from inside a message it sent.
        Win32Properties.AddWndProcHookCallback(window, (IntPtr _, uint msg, IntPtr w, IntPtr _, ref bool handled) =>
        {
            if (msg == created) Dispatcher.UIThread.Post(buttons.Created);
            else if (msg is WmDpiChanged or WmSettingChange) Dispatcher.UIThread.Post(buttons.Redraw);
            else if (msg == WmCommand && ((long)w >> 16 & 0xFFFF) == ThbnClicked)
            {
                var id = (int)((long)w & 0xFFFF);
                Dispatcher.UIThread.Post(() => buttons.Clicked(id));
                handled = true;
            }
            return IntPtr.Zero;
        });
    }

    public void Add(IReadOnlyList<TaskbarButton> buttons) => Send(15, buttons); // ThumbBarAddButtons

    public void Update(IReadOnlyList<TaskbarButton> buttons) => Send(16, buttons); // ThumbBarUpdateButtons

    private void Send(int method, IReadOnlyList<TaskbarButton> buttons)
    {
        if (_list == IntPtr.Zero) return;
        var size = GetSystemMetricsForDpi(SmCxIcon, GetDpiForWindow(_hwnd));
        var color = LightTaskbar() ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White;
        var icons = new List<IntPtr>();
        try
        {
            var native = stackalloc ThumbButton[buttons.Count];
            for (var i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                icons.Add(CreateIcon(b.Glyph, size, color));
                native[i] = new ThumbButton
                {
                    Mask = ThbIcon | ThbTooltip | ThbFlags, Id = (uint)b.Id, Icon = icons[i], Flags = b.Enabled ? 0 : ThbfDisabled,
                };
                b.Tip.AsSpan().CopyTo(new Span<char>(native[i].Tip, 259));
            }
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, ThumbButton*, int>)Method(method))(_list, _hwnd, (uint)buttons.Count, native));
            (_icons, icons) = (icons, _icons);
        }
        finally
        {
            // The ones the taskbar no longer shows, or never got.
            foreach (var icon in icons) DestroyIcon(icon);
        }
    }

    private void* Method(int index) => (*(void***)_list)[index];

    /// <summary>Settings › Personalisation › Colours: the mode of Windows itself, which the taskbar follows.</summary>
    private static bool LightTaskbar() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;

    /// <summary>A 24-unit glyph in one colour, <paramref name="size"/> pixels square. The caller destroys it.</summary>
    internal static IntPtr CreateIcon(string glyph, int size, Color color)
    {
        var pixels = Pixels(glyph, size, color);
        // All zeros: the 32-bit picture's own alpha says what is see-through.
        var mask = new byte[(size + 15) / 16 * 2 * size];
        var icon = new IconInfo { IsIcon = 1 };
        fixed (byte* p = pixels, m = mask)
        {
            icon.Color = CreateBitmap(size, size, 1, 32, p);
            icon.Mask = CreateBitmap(size, size, 1, 1, m);
        }
        try
        {
            var handle = CreateIconIndirect(icon);
            return handle != IntPtr.Zero ? handle : throw new Win32Exception("CreateIconIndirect");
        }
        finally
        {
            DeleteObject(icon.Color);
            DeleteObject(icon.Mask);
        }
    }

    /// <summary>The glyph as BGRA. Icons want the plain colour in every pixel, not one multiplied by its alpha.</summary>
    internal static byte[] Pixels(string glyph, int size, Color color)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(size / 24.0, size / 24.0)))
            context.DrawGeometry(Brushes.White, null, Geometry.Parse(glyph));
        var pixels = new byte[size * size * 4];
        fixed (byte* p = pixels) bitmap.CopyPixels(new PixelRect(0, 0, size, size), (IntPtr)p, pixels.Length, size * 4);
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2]) = (color.B, color.G, color.R);
        return pixels;
    }

    public void Dispose()
    {
        foreach (var icon in _icons) DestroyIcon(icon);
        _icons = [];
        if (_list == IntPtr.Zero) return;
        Marshal.Release(_list);
        _list = IntPtr.Zero;
    }

    private sealed class Win32Exception(string call) : Exception($"{call} failed");

    /// <summary>THUMBBUTTON (shobjidl_core.h).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ThumbButton
    {
        public uint Mask;
        public uint Id;
        public uint Bitmap;
        public IntPtr Icon;
        public fixed char Tip[260];
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(in IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bits, byte* pixels);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
