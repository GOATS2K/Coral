using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Win32;

namespace Coral.Desktop.Playback;

/// <summary>
/// One window's buttons in the taskbar (<see cref="ThumbnailToolbar"/>). The pictures are Coral's own glyphs, light on
/// a dark taskbar and dark on a light one.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsTaskbar(IntPtr window) : ITaskbar
{
    private readonly ThumbnailToolbar _toolbar = new(window);
    private List<WindowsIcon> _icons = [];

    /// <summary>Posted, so nothing calls Explorer from inside a message it sent.</summary>
    public static void Listen(Window window, TaskbarButtons buttons) => ThumbnailToolbar.Listen(window,
        created: () => Dispatcher.UIThread.Post(buttons.Created),
        clicked: id => Dispatcher.UIThread.Post(() => buttons.Clicked(id)),
        lookChanged: () => Dispatcher.UIThread.Post(buttons.Redraw));

    public void Add(IReadOnlyList<TaskbarButton> buttons) => Show(buttons, _toolbar.Add);

    public void Update(IReadOnlyList<TaskbarButton> buttons) => Show(buttons, _toolbar.Update);

    private void Show(IReadOnlyList<TaskbarButton> buttons, Action<IReadOnlyList<ThumbnailButton>> show)
    {
        var size = _toolbar.IconSize;
        var color = LightTaskbar() ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White;
        var icons = new List<WindowsIcon>();
        try
        {
            foreach (var b in buttons) icons.Add(WindowsIcon.FromPixels(Pixels(b.Glyph, size, color), size));
            show(buttons.Select((b, i) => new ThumbnailButton(b.Id, icons[i], b.Tip, b.Enabled)).ToList());
            (_icons, icons) = (icons, _icons);
        }
        finally
        {
            // The ones the taskbar no longer shows, or never got.
            foreach (var icon in icons) icon.Dispose();
        }
    }

    /// <summary>Settings › Personalisation › Colours: the mode of Windows itself, which the taskbar follows.</summary>
    private static bool LightTaskbar() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;

    /// <summary>
    /// A 24-unit glyph in one colour, <paramref name="size"/> pixels square, as BGRA. Icons want the plain colour in
    /// every pixel, not one multiplied by its alpha.
    /// </summary>
    internal static byte[] Pixels(string glyph, int size, Color color)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
        using (var context = bitmap.CreateDrawingContext())
        using (context.PushTransform(Matrix.CreateScale(size / 24.0, size / 24.0)))
            context.DrawGeometry(Brushes.White, null, Geometry.Parse(glyph));
        var pixels = new byte[size * size * 4];
        using var copy = new WriteableBitmap(bitmap.PixelSize, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var buffer = copy.Lock())
        {
            bitmap.CopyPixels(buffer, AlphaFormat.Unpremul);
            Marshal.Copy(buffer.Address, pixels, 0, pixels.Length);
        }
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2]) = (color.B, color.G, color.R);
        return pixels;
    }

    public void Dispose()
    {
        foreach (var icon in _icons) icon.Dispose();
        _icons = [];
    }
}
