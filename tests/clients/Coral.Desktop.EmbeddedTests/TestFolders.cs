using System.Runtime.CompilerServices;

// One server at a time: the tests share one data folder, and only one process may have it open.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// Coral's configuration is process-wide, so this process opens one data folder: <see cref="Data"/>, new and empty for
/// each run (CORAL_Paths__Data, which the built-in server and the standalone child both read). Never the real one.
/// </summary>
public static class TestFolders
{
    public static string Data { get; private set; } = null!;

    /// <summary>A copy of tests/Content: the music folder the library adds.</summary>
    public static string Music { get; private set; } = null!;

    public static string Content => Path.Combine(AppContext.BaseDirectory, "Content");

    [ModuleInitializer]
    internal static void Initialise()
    {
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
        var folder = Path.Combine(Path.GetTempPath(), "coral-desktop-embedded-tests", $"{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        return folder;
    }
}
