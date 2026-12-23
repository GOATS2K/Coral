using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace Coral.Desktop.Playback;

/// <summary>A button of the thumbnail toolbar, with its picture.</summary>
internal sealed record ThumbnailButton(int Id, WindowsIcon Icon, string Tip, bool Enabled);

/// <summary>
/// Windows' thumbnail toolbar: the buttons under a window's preview in the taskbar. All the Win32 and COM of it is
/// here; <see cref="WindowsTaskbar"/> uses it as normal C#. A call that fails throws.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ThumbnailToolbar
{
    private readonly IntPtr _window;
    private readonly ITaskbarList3 _taskbar = (ITaskbarList3)new TaskbarList();

    public ThumbnailToolbar(IntPtr window)
    {
        _window = window;
        _taskbar.HrInit();
    }

    /// <summary>The pixels a small icon is wide at the window's scaling.</summary>
    public int IconSize => GetSystemMetricsForDpi(SM_CXICON, GetDpiForWindow(_window));

    /// <summary>Windows allows this once per taskbar button; after that, <see cref="Update"/>.</summary>
    public void Add(IReadOnlyList<ThumbnailButton> buttons) => _taskbar.ThumbBarAddButtons(_window, buttons.Count, Native(buttons));

    public void Update(IReadOnlyList<ThumbnailButton> buttons) => _taskbar.ThumbBarUpdateButtons(_window, buttons.Count, Native(buttons));

    /// <summary>
    /// What Windows tells the window, called from inside the message: <paramref name="created"/> for a new taskbar
    /// button, <paramref name="clicked"/> with a button's id, <paramref name="lookChanged"/> when the scaling or
    /// Windows' colours change.
    /// </summary>
    public static void Listen(Window window, Action created, Action<int> clicked, Action lookChanged)
    {
        var createdMessage = RegisterWindowMessage("TaskbarButtonCreated");
        Win32Properties.AddWndProcHookCallback(window, (IntPtr _, uint message, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            if (message == createdMessage) created();
            else if (message is WM_DPICHANGED or WM_SETTINGCHANGE) lookChanged();
            else if (message == WM_COMMAND && HighWord(wParam) == THBN_CLICKED)
            {
                clicked(LowWord(wParam));
                handled = true;
            }
            return IntPtr.Zero;
        });
    }

    private static int LowWord(IntPtr value) => (int)((long)value & 0xFFFF);
    private static int HighWord(IntPtr value) => (int)((long)value >> 16 & 0xFFFF);

    private static THUMBBUTTON[] Native(IReadOnlyList<ThumbnailButton> buttons) => buttons.Select(b => new THUMBBUTTON
    {
        dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS,
        iId = (uint)b.Id,
        hIcon = b.Icon.DangerousGetHandle(),
        szTip = b.Tip,
        dwFlags = b.Enabled ? THBF_ENABLED : THBF_DISABLED,
    }).ToArray();

    // MARK: shobjidl_core.h and winuser.h, with their own names

    private const uint WM_SETTINGCHANGE = 0x001A, WM_COMMAND = 0x0111, WM_DPICHANGED = 0x02E0;
    private const int THBN_CLICKED = 0x1800;
    private const uint THB_ICON = 0x2, THB_TOOLTIP = 0x4, THB_FLAGS = 0x8;
    private const uint THBF_ENABLED = 0x0, THBF_DISABLED = 0x1;
    private const int SM_CXICON = 11;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct THUMBBUTTON
    {
        public uint dwMask;
        public uint iId;
        public uint iBitmap;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szTip;
        public uint dwFlags;
    }

    /// <summary>
    /// COM finds a method by its place in the list, so the ones Coral doesn't call are here too, without their
    /// parameters, and the order must stay.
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
        void ThumbBarAddButtons(IntPtr hwnd, int cButtons, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] pButton);
        void ThumbBarUpdateButtons(IntPtr hwnd, int cButtons, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] pButton);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);
}

/// <summary>An icon of our own (an HICON). Dispose it once Windows no longer shows it.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsIcon : SafeHandle
{
    private WindowsIcon(IntPtr icon) : base(IntPtr.Zero, ownsHandle: true) => SetHandle(icon);

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle() => DestroyIcon(handle);

    /// <summary>A square icon from BGRA pixels, not multiplied by their alpha.</summary>
    public static WindowsIcon FromPixels(byte[] bgra, int size)
    {
        // All zeros: the picture's own alpha says what is see-through. Its rows are whole 16-bit words of 1-bit pixels.
        var mask = new byte[(size + 15) / 16 * 2 * size];
        var info = new ICONINFO { fIcon = true, hbmColor = CreateBitmap(size, size, 1, 32, bgra), hbmMask = CreateBitmap(size, size, 1, 1, mask) };
        try
        {
            var icon = CreateIconIndirect(info);
            return icon != IntPtr.Zero ? new WindowsIcon(icon) : throw new Win32Exception();
        }
        finally
        {
            DeleteObject(info.hbmColor);
            DeleteObject(info.hbmMask);
        }
    }

    // MARK: winuser.h and wingdi.h, with their own names

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr CreateIconIndirect(in ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, byte[] lpBits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr ho);
}
