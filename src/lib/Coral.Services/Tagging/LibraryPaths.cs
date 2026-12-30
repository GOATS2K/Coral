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

    /// <summary>
    /// The path with each link or junction on it replaced by where it leads, also the links on the way there (parts that
    /// don't exist stay).
    /// </summary>
    public static string RealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full) ?? "";
        var left = new Stack<string>(Parts(full).Reverse());
        var links = 0;
        while (left.TryPop(out var part))
        {
            if (part == "..")
            {
                // From where the link before it leads, as the system does it
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }
            var next = Path.Combine(current, part);
            // Links in a circle lead nowhere, as in Steps
            if (links == 40 || LinkTarget(next) is not { } target)
            {
                current = next;
                continue;
            }
            links++;
            if (Path.IsPathRooted(target))
                current = Path.GetFullPath(Path.GetPathRoot(target)!, current);
            foreach (var targetPart in Parts(target).Reverse())
                left.Push(targetPart);
        }
        return current;
    }

    private static string? LinkTarget(string path) =>
        (Directory.Exists(path) ? new DirectoryInfo(path) : (FileSystemInfo)new FileInfo(path)).LinkTarget;

    /// <summary>The names in a path, without its root and "."; ".." stays.</summary>
    private static IEnumerable<string> Parts(string path) =>
        path[(Path.GetPathRoot(path) ?? "").Length..]
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Where(part => part != ".");
}
