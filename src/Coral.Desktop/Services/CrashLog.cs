namespace Coral.Desktop.Services;

/// <summary>
/// Startup and unhandled failures, appended to "Coral Desktop/crash.log" in the user's app data folder. On Windows
/// the app has no console, so without this a failure leaves no trace.
/// </summary>
public static class CrashLog
{
    public static string Path { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Coral Desktop", "crash.log");

    public static void Write(string what, object error)
    {
        var entry = $"{DateTimeOffset.Now:O} {what}: {error}{Environment.NewLine}";
        Console.Error.Write($"[Coral] {entry}");
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, entry);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't write {Path}: {e.Message}");
        }
    }
}
