using Avalonia;

namespace Coral.Desktop.Services;

/// <summary>Where the main window was: its position in screen pixels, its size in the app's own units.</summary>
public sealed record WindowPlace(int X, int Y, double Width, double Height, bool Maximized = false)
{
    /// <summary>One screen's work area (without the taskbar or Dock), in screen pixels.</summary>
    internal sealed record Screen(PixelRect Work, double Scale);

    /// <summary>The top strip to grab the window by: this much of it must be on a screen.</summary>
    private const int GrabWidth = 100, GrabHeight = 20;

    /// <summary>
    /// The place to open at: this one when its top strip can still be grabbed, else the middle of the first screen
    /// (the screen it was on is gone). Never larger than that screen's work area, never under the minimum.
    /// </summary>
    internal WindowPlace Fit(IReadOnlyList<Screen> screens, Size minimum)
    {
        if (screens.Count == 0) return this;
        var on = screens.FirstOrDefault(Holds);
        var screen = on ?? screens[0];
        var work = screen.Work;
        var width = Math.Max(minimum.Width, Math.Min(Width, work.Width / screen.Scale));
        var height = Math.Max(minimum.Height, Math.Min(Height, work.Height / screen.Scale));
        var pixels = PixelSize.FromSize(new Size(width, height), screen.Scale);
        if (on is null)
            return this with
            {
                Width = width, Height = height,
                X = work.X + Math.Max(0, (work.Width - pixels.Width) / 2),
                Y = work.Y + Math.Max(0, (work.Height - pixels.Height) / 2),
            };
        if (width == Width && height == Height) return this;
        // It shrank to this screen: all of it fits, so show all of it.
        return this with
        {
            Width = width, Height = height,
            X = Math.Max(work.X, Math.Min(X, work.Right - pixels.Width)),
            Y = Math.Max(work.Y, Math.Min(Y, work.Bottom - pixels.Height)),
        };
    }

    private bool Holds(Screen screen)
    {
        var strip = new PixelRect(X, Y, (int)(Width * screen.Scale), (int)(GrabHeight * 2 * screen.Scale));
        var shown = strip.Intersect(screen.Work);
        return shown.Width >= GrabWidth * screen.Scale && shown.Height >= GrabHeight * screen.Scale;
    }
}
