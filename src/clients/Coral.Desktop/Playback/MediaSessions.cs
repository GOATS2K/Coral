using Avalonia.Controls;

namespace Coral.Desktop.Playback;

/// <summary>The OS media session for this platform, or one that does nothing when there's none (or it fails).</summary>
public static class MediaSessions
{
    public static IMediaSession Create(Window main)
    {
        try
        {
            if (OperatingSystem.IsMacOS()) return new MacMediaSession();
            if (OperatingSystem.IsLinux()) return new LinuxMediaSession(Path.Combine(Services.AppData.Cache, "media-controls"));
#if WINDOWS
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763) && main.TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != IntPtr.Zero)
                return new WindowsMediaSession(hwnd);
#endif
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls unavailable: {e.Message}");
        }
        return new NoMediaSession();
    }
}
