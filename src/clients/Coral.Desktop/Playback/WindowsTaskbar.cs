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
internal sealed class WindowsTaskbar : ITaskbar
{
    private const uint WmSettingChange = 0x001A, WmCommand = 0x0111, WmDpiChanged = 0x02E0;
    private const int ThbnClicked = 0x1800;
    private const uint ThbIcon = 2, ThbTooltip = 4, ThbFlags = 8;
    private const uint ThbfDisabled = 1;
    private const int SmCxIcon = 11;

    private readonly IntPtr _hwnd;
    private readonly ITaskbarList3 _list = (ITaskbarList3)new TaskbarList();
    private List<IntPtr> _icons = [];

    public WindowsTaskbar(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _list.HrInit();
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

    public void Add(IReadOnlyList<TaskbarButton> buttons) => Send(_list.ThumbBarAddButtons, buttons);

    public void Update(IReadOnlyList<TaskbarButton> buttons) => Send(_list.ThumbBarUpdateButtons, buttons);

    private void Send(Action<IntPtr, int, ThumbButton[]> send, IReadOnlyList<TaskbarButton> buttons)
    {
        var size = GetSystemMetricsForDpi(SmCxIcon, GetDpiForWindow(_hwnd));
        var color = LightTaskbar() ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White;
        var icons = new List<IntPtr>();
        try
        {
            foreach (var b in buttons) icons.Add(CreateIcon(b.Glyph, size, color));
            send(_hwnd, buttons.Count, buttons.Select((b, i) => new ThumbButton
            {
                Mask = ThbIcon | ThbTooltip | ThbFlags, Id = (uint)b.Id, Icon = icons[i], Tip = b.Tip, Flags = b.Enabled ? 0 : ThbfDisabled,
            }).ToArray());
            (_icons, icons) = (icons, _icons);
        }
        finally
        {
            // The ones the taskbar no longer shows, or never got.
            foreach (var icon in icons) DestroyIcon(icon);
        }
    }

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
        icon.Color = CreateBitmap(size, size, 1, 32, pixels);
        icon.Mask = CreateBitmap(size, size, 1, 1, mask);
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
    internal static unsafe byte[] Pixels(string glyph, int size, Color color)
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
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Tip;
        public uint Flags;
    }

    /// <summary>
    /// Windows' taskbar (shobjidl_core.h). COM finds a method by its place in the list, so the ones Coral doesn't call
    /// are here too, without their parameters, and the order must stay.
    /// </summary>
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab();
        void DeleteTab();
        void ActivateTab();
        void SetActiveAlt();
        void MarkFullscreenWindow();
        void SetProgressValue();
        void SetProgressState();
        void RegisterTab();
        void UnregisterTab();
        void SetTabOrder();
        void SetTabActive();
        void ThumbBarAddButtons(IntPtr window, int count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
        void ThumbBarUpdateButtons(IntPtr window, int count, [MarshalAs(UnmanagedType.LPArray)] ThumbButton[] buttons);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList;

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public uint HotspotX;
        public uint HotspotY;
        public IntPtr Mask;
        public IntPtr Color;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(in IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bits, byte[] pixels);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
