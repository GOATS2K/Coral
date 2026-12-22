using System.Runtime.CompilerServices;
using Xunit;

// One server at a time: the tests share one data folder, and only one process may have it open
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Coral.Api.EmbeddedTests;

/// <summary>
/// Coral's configuration is process-wide, so this process opens one data folder: <see cref="Data"/>, new and empty
/// for each run. Other folders are opened by child processes (<see cref="StandaloneServer"/>, <see cref="Runner"/>).
/// </summary>
public static class TestFolders
{
    public static string Data { get; private set; } = null!;

    /// <summary>A copy of tests/Content, so the servers index the same paths.</summary>
    public static string Music { get; private set; } = null!;

    public static string Content => Path.Combine(AppContext.BaseDirectory, "Content");

    [ModuleInitializer]
    internal static void Initialise()
    {
        // Always a new folder, even when CORAL_Paths__Data is set: these tests write and lock it
        Data = New("data");
        Environment.SetEnvironmentVariable("CORAL_Paths__Data", Data);

        Music = New("music");
        foreach (var file in Directory.EnumerateFiles(Content, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(Music, Path.GetRelativePath(Content, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>A new empty folder under this run's temp folder.</summary>
    public static string New(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "coral-embedded-tests", $"{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Copies a data folder no server has open.</summary>
    public static string CopyOf(string folder)
    {
        var copy = New("copy");
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(copy, Path.GetRelativePath(folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        return copy;
    }

    /// <summary>Each file's name, size and write time, to see that nothing changed.</summary>
    public static List<string> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f))
            .Select(f => $"{Path.GetRelativePath(folder, f.FullName)} {f.Length} {f.LastWriteTimeUtc:O}")
            .Order()
            .ToList();
}
