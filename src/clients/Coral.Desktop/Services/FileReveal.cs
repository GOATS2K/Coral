using System.Diagnostics;
using System.Text;
using Tmds.DBus.Protocol;

namespace Coral.Desktop.Services;

/// <summary>
/// Shows a file in Explorer, Finder or the Linux file manager, selected. Windows: the shell's own call
/// (<see cref="WindowsShell"/>). macOS: <c>open -R</c>. Linux: the file manager's D-Bus ShowItems, else the folder with
/// xdg-open.
/// </summary>
public static class FileReveal
{
    /// <summary>The menu item's name on this system.</summary>
    public static string MenuLabel =>
        OperatingSystem.IsWindows() ? "Show in Explorer" : OperatingSystem.IsMacOS() ? "Show in Finder" : "Show in folder";

    /// <summary>For tests: replaces the reveal (the path in, whether a window opened out).</summary>
    internal static Func<string, Task<bool>>? Override { get; set; }

    /// <summary>Shows the file and doesn't wait (Show log).</summary>
    public static void Show(string path) => _ = ShowAsync(path);

    /// <summary>Shows the file selected, or its folder. False when nothing could be opened.</summary>
    public static async Task<bool> ShowAsync(string path)
    {
        if (Override is { } fake) return await fake(path);
        try
        {
            if (OperatingSystem.IsWindows() && File.Exists(path) && WindowsShell.ShowSelected(path)) return true;
            if (OperatingSystem.IsLinux() && File.Exists(path) && await ShowItems(path)) return true;
            using var process = Process.Start(Command(path));
            return process is not null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] couldn't show {path}: {e.Message}");
            return false;
        }
    }

    /// <summary>The program that shows the file: macOS selects it; Windows and Linux open its folder.</summary>
    internal static ProcessStartInfo Command(string path)
    {
        var exists = File.Exists(path);
        var folder = Path.GetDirectoryName(path) ?? path;
        if (OperatingSystem.IsWindows())
            return new ProcessStartInfo("explorer.exe", [folder]);
        if (OperatingSystem.IsMacOS())
            return exists ? new ProcessStartInfo("open", ["-R", path]) : new ProcessStartInfo("open", [folder]);
        return new ProcessStartInfo("xdg-open", [folder]);
    }

    /// <summary>
    /// org.freedesktop.FileManager1.ShowItems: Files, Dolphin, Nemo, Caja and others open the folder with the file
    /// selected. False with no session bus or no file manager on it.
    /// </summary>
    private static async Task<bool> ShowItems(string path)
    {
        if (Coral.Desktop.Playback.LinuxMediaSession.SessionBus() is not { } address) return false;
        try
        {
            using var connection = new Connection(address);
            await connection.ConnectAsync();
            MessageBuffer message;
            {
                using var writer = connection.GetMessageWriter();
                writer.WriteMethodCallHeader("org.freedesktop.FileManager1", "/org/freedesktop/FileManager1",
                    "org.freedesktop.FileManager1", "ShowItems", "ass");
                var array = writer.WriteArrayStart(DBusType.String);
                writer.WriteString(FileUri(path));
                writer.WriteArrayEnd(array);
                writer.WriteString(""); // startup id
                message = writer.CreateMessage();
            }
            await connection.CallMethodAsync(message);
            return true;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] no file manager on D-Bus: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// A file:// URI for an absolute path: every byte outside the unreserved set and "/" is percent-encoded, so "#",
    /// "%", "?", spaces and Japanese letters survive (System.Uri would read "#" as a fragment).
    /// </summary>
    internal static string FileUri(string path)
    {
        var text = new StringBuilder("file://");
        foreach (var b in Encoding.UTF8.GetBytes(path))
        {
            var c = (char)b;
            if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '.' or '_' or '~' or '/')
                text.Append(c);
            else
                text.Append('%').Append(b.ToString("X2"));
        }
        return text.ToString();
    }
}
