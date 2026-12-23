using System.Runtime.InteropServices;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using OperatingSystem = System.OperatingSystem;

namespace Coral.Services.Indexer;

/// <summary>
/// One spelling for a music folder's path. A scan stores each file as <see cref="FileInfo.FullName"/> (from
/// <see cref="Path.GetFullPath(string)"/>); a library stored as "C:/Music", "/music//x", "../x" or a relative path
/// once looked like it had lost every file, and a scan deleted them all.
/// </summary>
public static class LibraryPaths
{
    /// <summary>Paths that name the same folder: case doesn't count on Windows and macOS.</summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// The full path, with one kind of separator, no doubled separators, "." or "..", no separator at the end (except
    /// a root), and on Windows long names in place of 8.3 short names (RUNNER~1).
    /// </summary>
    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows())
            full = LongPath(full);
        return Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>
    /// Every file under a folder, as SearchOption.AllDirectories lists them. A folder that can't be read throws: never
    /// set IgnoreInaccessible (EnumerationOptions' default), or the tracks in it look deleted.
    /// </summary>
    public static EnumerationOptions AllFiles { get; } = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        MatchType = MatchType.Win32,
    };

    public static bool Same(string a, string b) => Comparer.Equals(Normalize(a), Normalize(b));

    /// <summary>The library of this folder, in any spelling of its path (a library stored before paths had one spelling too).</summary>
    public static async Task<MusicLibrary?> FindLibrary(this CoralDbContext context, string path)
    {
        var normal = Normalize(path);
        var libraries = await context.MusicLibraries.Where(l => l.LibraryPath != "").ToListAsync();
        return libraries.FirstOrDefault(l => Comparer.Equals(l.LibraryPath, normal))
               ?? libraries.FirstOrDefault(l => Same(l.LibraryPath, normal));
    }

    /// <summary>The path with long names, or the path as it is when it doesn't exist.</summary>
    private static string LongPath(string path)
    {
        var buffer = new char[1024];
        var length = GetLongPathNameW(path, buffer, (uint)buffer.Length);
        if (length > buffer.Length)
        {
            buffer = new char[length];
            length = GetLongPathNameW(path, buffer, (uint)buffer.Length);
        }
        return length == 0 || length > buffer.Length ? path : new string(buffer, 0, (int)length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, char[] longPath, uint bufferLength);
}

/// <summary>
/// The folders of a library whose files are missing because the folder is out of reach: a mount point left empty, or
/// a link to a drive that's gone. A folder deleted with its files is not one of them.
/// </summary>
internal class UnreachableFolders(string root)
{
    private readonly string _prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
    private readonly Dictionary<string, string?> _seen = new(StringComparer.Ordinal);

    /// <summary>The unreachable folder <paramref name="filePath"/> is in, or null.</summary>
    public string? Of(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        var walked = new List<string>();
        string? found = null;
        while (dir != null && dir.Length > _prefix.Length && dir.StartsWith(_prefix, StringComparison.Ordinal))
        {
            if (_seen.TryGetValue(dir, out found))
                break;
            walked.Add(dir);
            if (Directory.Exists(dir))
            {
                found = IsEmpty(dir) ? dir : null;
                break;
            }
            if (IsLink(dir))
            {
                found = dir;   // a link whose target is gone
                break;
            }
            dir = Path.GetDirectoryName(dir);   // deleted: is its parent there?
        }
        foreach (var path in walked)
            _seen[path] = found;
        return found;
    }

    /// <summary>A link (to a drive that's gone: Directory.Exists said no). A path that isn't there at all is no link,
    /// even where reading it throws (file not found).</summary>
    private static bool IsLink(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).LinkTarget != null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsEmpty(string dir)
    {
        try
        {
            return !Directory.EnumerateFileSystemEntries(dir).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
