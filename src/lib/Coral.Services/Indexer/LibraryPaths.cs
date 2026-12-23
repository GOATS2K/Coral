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

    /// <summary>The library of this folder, in any spelling of its path (a library stored before paths had one spelling too).</summary>
    public static async Task<MusicLibrary?> FindLibrary(this CoralDbContext context, string path)
    {
        var normal = Normalize(path);
        var libraries = await context.MusicLibraries.Where(l => l.LibraryPath != "").ToListAsync();
        return libraries.FirstOrDefault(l => Comparer.Equals(Normalize(l.LibraryPath), normal));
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
