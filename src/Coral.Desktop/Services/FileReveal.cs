using System.Diagnostics;

namespace Coral.Desktop.Services;

/// <summary>Shows a file in Explorer or Finder, selected; elsewhere opens its folder.</summary>
public static class FileReveal
{
    public static void Show(string path)
    {
        try
        {
            var start = Command(path);
            using var _ = Process.Start(start);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] couldn't show {path}: {e.Message}");
        }
    }

    internal static ProcessStartInfo Command(string path)
    {
        var exists = File.Exists(path);
        var folder = Path.GetDirectoryName(path) ?? path;
        if (OperatingSystem.IsWindows())
            return new ProcessStartInfo("explorer.exe", exists ? $"/select,\"{path}\"" : $"\"{folder}\"");
        if (OperatingSystem.IsMacOS())
            return exists ? new ProcessStartInfo("open", ["-R", path]) : new ProcessStartInfo("open", [folder]);
        return new ProcessStartInfo("xdg-open", [folder]);
    }
}
