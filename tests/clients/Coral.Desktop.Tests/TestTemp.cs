using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Coral.Desktop.Tests;

/// <summary>
/// One temp folder per test run (coral-desktop-tests/&lt;pid&gt;), deleted when the run exits; runs that crashed before
/// cleaning up are swept on the next start. Tests put every folder and file they make under <see cref="Root"/>.
/// </summary>
public static class TestTemp
{
    private static readonly string Parent = Path.Combine(Path.GetTempPath(), "coral-desktop-tests");

    public static string Root { get; } = Path.Combine(Parent, Environment.ProcessId.ToString());

    /// <summary>A new, empty folder under <see cref="Root"/>.</summary>
    public static DirectoryInfo Dir(string prefix) => Directory.CreateDirectory(Path.Combine(Root, $"{prefix}-{Guid.NewGuid():N}"));

    [ModuleInitializer]
    internal static void Init()
    {
        Sweep();
        // As Program does at the start.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        // Coral's configuration is process-wide: a built-in server started by a test never opens the real data folder.
        Environment.SetEnvironmentVariable("CORAL_Paths__Data", Path.Combine(Root, "coral-data"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Delete(Root);
            // The parent too, once no other run is using it.
            try
            {
                if (Directory.Exists(Parent) && !Directory.EnumerateFileSystemEntries(Parent).Any()) Directory.Delete(Parent);
            }
            catch (IOException)
            {
                // Another run just made its folder.
            }
        };
    }

    private static void Sweep()
    {
        if (!Directory.Exists(Parent)) return;
        foreach (var run in Directory.GetDirectories(Parent))
            if (int.TryParse(Path.GetFileName(run), out var pid) && pid != Environment.ProcessId && !Running(pid)) Delete(run);
    }

    private static bool Running(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void Delete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file still open at exit: the next run's sweep takes it.
        }
    }
}
