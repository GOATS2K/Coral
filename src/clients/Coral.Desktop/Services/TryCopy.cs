using System.Reflection;

namespace Coral.Desktop.Services;

/// <summary>
/// A try copy: a branch built by .kiruna/try-desktop.ps1 with -p:CoralTryTask=&lt;task&gt;, which runs beside the user's
/// own Coral. Its window title names the task so the two can be told apart. Normal builds have no task.
/// </summary>
public static class TryCopy
{
    public const string MetadataKey = "CoralTryTask";

    /// <summary>The task number this build is a try copy of, or null.</summary>
    public static string? Task { get; } = TaskOf(typeof(TryCopy).Assembly);

    /// <summary>The window title: "Coral", or "Coral (try 429)" for a try copy.</summary>
    public static string Title => TitleFor(Task);

    /// <summary>The server's data variable (Coral.Configuration), for the built-in server of task 419.</summary>
    public const string ServerDataVariable = "CORAL_Paths__Data";

    /// <summary>
    /// A try copy's built-in server keeps its config and data in the try copy's own folder ("server" in
    /// <see cref="AppData.Root"/>), also when the exe is started by hand. Call first in Main. Does nothing in a normal
    /// build, or when CORAL_Paths__Data is already set.
    /// </summary>
    public static void KeepServerDataApart()
    {
        if (ServerDataFor(Task, Environment.GetEnvironmentVariable(ServerDataVariable), AppData.Root) is { } data)
            Environment.SetEnvironmentVariable(ServerDataVariable, data);
    }

    /// <summary>The server data folder to set, or null to leave it.</summary>
    internal static string? ServerDataFor(string? task, string? current, string root) =>
        task is { Length: > 0 } && string.IsNullOrEmpty(current) ? Path.Combine(root, "server") : null;

    internal static string? TaskOf(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == MetadataKey)?.Value is { Length: > 0 } t
            ? t.Trim() : null;

    internal static string TitleFor(string? task) => task is { Length: > 0 } t ? $"Coral (try {t})" : "Coral";
}
