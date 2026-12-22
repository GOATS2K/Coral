namespace Coral.Desktop.Services;

/// <summary>
/// Where the app keeps its session, preferences, cache, download index and logs: "Coral Desktop" in the user's app
/// data. CORAL_DESKTOP_DATA moves all of it, the default download folder and the one-Coral-per-user lock, so a test
/// copy can run beside the user's own without touching their sign-in. A try copy always has one (<see cref="Override"/>).
/// </summary>
public static class AppData
{
    public const string Variable = "CORAL_DESKTOP_DATA";

    /// <summary>
    /// The override, when set to a path. A try copy (<see cref="TryCopy"/>) started without it, from a pinned taskbar
    /// icon or its folder, uses "Coral Try\data" in local app data: it never opens the user's own data.
    /// </summary>
    public static string? Override => OverrideFor(Environment.GetEnvironmentVariable(Variable), TryCopy.Task,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify));

    /// <summary>The try copies' folder in local app data (.kiruna/try-desktop.ps1 uses the same).</summary>
    public const string TryFolder = "Coral Try";

    internal static string? OverrideFor(string? value, string? tryTask, string localAppData) =>
        Parse(value) ?? (tryTask is { Length: > 0 } ? Path.Combine(localAppData, TryFolder, "data") : null);

    public static string Root => RootFor(Override);

    /// <summary>
    /// The HTTP cache: the platform's cache folder (~/Library/Caches on macOS, $XDG_CACHE_HOME or ~/.cache on Linux,
    /// local app data on Windows), or "cache" in the CORAL_DESKTOP_DATA folder.
    /// </summary>
    public static string Cache => CacheFor(Override, OperatingSystem.IsMacOS(), OperatingSystem.IsLinux(), Environment.GetEnvironmentVariable("XDG_CACHE_HOME"));

    /// <summary>
    /// Moves a cache from where earlier versions kept it (Root/cache) to <see cref="Cache"/>, once, so offline browsing
    /// keeps what it had. A failed move leaves both alone; the cache refills online.
    /// </summary>
    public static void MoveOldCache() => MoveOldCache(Path.Combine(Root, "cache"), Cache);

    internal static void MoveOldCache(string old, string cache)
    {
        if (old == cache || !Directory.Exists(old) || Directory.Exists(cache)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            Directory.Move(old, cache);
            Console.Error.WriteLine($"[Coral] moved the cache to {cache}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't move the cache to {cache}: {e.Message}");
        }
    }

    internal static string CacheFor(string? over, bool mac, bool linux, string? xdg)
    {
        if (over is not null) return Path.Combine(over, "cache");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (mac) return Path.Combine(home, "Library", "Caches", "Coral Desktop");
        if (linux) return Path.Combine(xdg is { Length: > 0 } x && Path.IsPathRooted(x) ? x : Path.Combine(home, ".cache"), "Coral Desktop");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Coral Desktop", "cache");
    }

    /// <summary>The single-instance name: its own per data folder when overridden.</summary>
    public static string InstanceName => InstanceNameFor(Override);

    internal static string? Parse(string? value) => value is { Length: > 0 } d ? Path.GetFullPath(d) : null;
    internal static string RootFor(string? over) => over ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Coral Desktop");
    internal static string InstanceNameFor(string? over) => over is { } d ? $"{SingleInstance.DefaultName}|{d}" : SingleInstance.DefaultName;
}
