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

    internal static string? TaskOf(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == MetadataKey)?.Value is { Length: > 0 } t
            ? t.Trim() : null;

    internal static string TitleFor(string? task) => task is { Length: > 0 } t ? $"Coral (try {t})" : "Coral";
}
