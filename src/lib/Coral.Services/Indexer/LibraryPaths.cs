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
/// The folders of a library whose files are missing because the folder is out of reach, and not deleted: the folder
/// that held the files is there and empty (a mount point left empty), a folder above it is a link to a drive that's
/// gone, or a folder above it is an empty mount point (a reparse point on Windows, in /proc/self/mountinfo or
/// /etc/fstab on Linux). An empty "Artist" folder left after its only album folder was deleted is none of them.
/// </summary>
internal class UnreachableFolders(string root)
{
    private readonly string _prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
    private readonly Dictionary<string, string?> _seen = new(StringComparer.Ordinal);
    private HashSet<string>? _mountPoints;

    /// <summary>The unreachable folder <paramref name="filePath"/> is in, or null.</summary>
    public string? Of(string filePath)
    {
        var folder = Path.GetDirectoryName(filePath);
        if (folder == null || !InLibrary(folder))
            return null;
        if (!_seen.TryGetValue(folder, out var found))
            _seen[folder] = found = Find(folder);
        return found;
    }

    private bool InLibrary(string dir) => dir.Length > _prefix.Length && dir.StartsWith(_prefix, StringComparison.Ordinal);

    private string? Find(string folder)
    {
        if (Directory.Exists(folder))
            return IsEmpty(folder) ? folder : null;   // it held the files
        for (var dir = folder; dir != null && InLibrary(dir); dir = Path.GetDirectoryName(dir))
        {
            if (Directory.Exists(dir))
                return IsEmpty(dir) && IsMountPoint(dir) ? dir : null;
            if (IsLink(dir))
                return dir;   // a link whose target is gone
        }
        return null;   // deleted
    }

    private bool IsMountPoint(string dir)
    {
        try
        {
            if (File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
                return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        _mountPoints ??= ReadMountPoints();
        return _mountPoints.Contains(Path.TrimEndingDirectorySeparator(dir));
    }

    /// <summary>Linux: where drives are mounted, and where fstab mounts them (a drive not mounted is only there).</summary>
    private static HashSet<string> ReadMountPoints()
    {
        var points = new HashSet<string>(StringComparer.Ordinal);
        if (!OperatingSystem.IsLinux())
            return points;
        Read("/proc/self/mountinfo", 4);
        Read("/etc/fstab", 1);
        return points;

        void Read(string file, int field)
        {
            try
            {
                foreach (var line in File.ReadLines(file))
                {
                    var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length > field && !fields[0].StartsWith('#'))
                        points.Add(Path.TrimEndingDirectorySeparator(Unescape(fields[field])));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Octal escapes of mount tables: "\040" is a space.</summary>
    private static string Unescape(string path) =>
        System.Text.RegularExpressions.Regex.Replace(path, @"\\([0-7]{3})",
            m => ((char)Convert.ToInt32(m.Groups[1].Value, 8)).ToString());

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
