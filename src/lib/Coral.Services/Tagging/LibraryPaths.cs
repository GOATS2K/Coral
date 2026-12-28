namespace Coral.Services.Tagging;

/// <summary>How the tag editor compares paths, and tells whether one is in a music folder.</summary>
public static class LibraryPaths
{
    /// <summary>Windows and macOS ignore case in names; Linux doesn't.</summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Whether a path is inside the folder, after resolving ".." and every link or junction on the way: a link that
    /// leads out of the music folder is outside, so nothing is written through it.
    /// </summary>
    public static bool IsInside(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root))
            return false;
        var full = RealPath(path);
        var folder = Path.TrimEndingDirectorySeparator(RealPath(root)) + Path.DirectorySeparatorChar;
        return full.StartsWith(folder, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A file's path, and for a link the file it leads to, step by step: another link, then the real file.</summary>
    public static List<string> Steps(string path)
    {
        List<string> steps = [path];
        // Links in a circle lead nowhere: Linux gives up after 40 too
        while (steps.Count <= 40 && new FileInfo(path).LinkTarget is { } target)
            steps.Add(path = Path.GetFullPath(target, RealPath(Path.GetDirectoryName(path)!)));
        return steps;
    }

    /// <summary>The path with each link or junction on it replaced by where it leads (parts that don't exist stay).</summary>
    public static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.Exists && info.LinkTarget != null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                current = Path.GetFullPath(target.FullName);
        }
        return current;
    }
}
