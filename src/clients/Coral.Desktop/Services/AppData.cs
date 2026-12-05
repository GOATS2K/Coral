namespace Coral.Desktop.Services;

/// <summary>
/// Where the app keeps its session, preferences, cache, download index and logs: "Coral Desktop" in the user's app
/// data. CORAL_DESKTOP_DATA moves all of it, the default download folder and the one-Coral-per-user lock, so a test
/// copy can run beside the user's own without touching their sign-in.
/// </summary>
public static class AppData
{
    public const string Variable = "CORAL_DESKTOP_DATA";

    /// <summary>The override, when set to a path.</summary>
    public static string? Override => Parse(Environment.GetEnvironmentVariable(Variable));

    public static string Root => RootFor(Override);

    /// <summary>The single-instance name: its own per data folder when overridden.</summary>
    public static string InstanceName => InstanceNameFor(Override);

    internal static string? Parse(string? value) => value is { Length: > 0 } d ? Path.GetFullPath(d) : null;
    internal static string RootFor(string? over) => over ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Coral Desktop");
    internal static string InstanceNameFor(string? over) => over is { } d ? $"{SingleInstance.DefaultName}|{d}" : SingleInstance.DefaultName;
}
