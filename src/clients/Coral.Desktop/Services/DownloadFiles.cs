using System.Text.Json;
using System.Text.RegularExpressions;
using Coral.Desktop.Api;
using Microsoft.Data.Sqlite;

namespace Coral.Desktop.Services;

/// <summary>What <see cref="DownloadFiles.Check"/> says about two folders. Unknown: one can't be read or written now.</summary>
internal enum FolderCheck { Unknown, SameFolder, SameDrive, OtherDrive }

/// <summary>
/// The disk for downloads: the list (<see cref="DownloadDatabase"/>), and the files in the download folder. Only <see cref="DownloadWorker"/> and its
/// jobs call it, off the window's thread (and the store once, to read the list before the window shows). The folder can
/// hold other files too (the user picks it), so only a name Coral itself gives is ever deleted:
/// &lt;track id&gt;.&lt;container&gt;, and that with .part while it downloads.
/// </summary>
/// <param name="directory">The folder the list is in.</param>
internal partial class DownloadFiles(string directory)
{
    private readonly string _databaseFile = Path.Combine(directory, "downloads.db");
    private readonly DownloadDatabase _database = new(Path.Combine(directory, "downloads.db"));
    /// <summary>The whole list in one file, from before the database. The first start moves it there.</summary>
    private readonly string _oldList = Path.Combine(directory, "downloads.json");

    [GeneratedRegex(@"\A[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\.[A-Za-z0-9]{1,16}(\.part)?\z")]
    private static partial Regex OwnName();

    private static bool IsDiskError(Exception e) => e is IOException or UnauthorizedAccessException;

    // MARK: The list

    public DownloadIndex Load()
    {
        try
        {
            if (_database.Load() is { } index)
            {
                File.Delete(_oldList);
                return index;
            }
            if (File.Exists(_oldList) && JsonSerializer.Deserialize<DownloadIndex>(File.ReadAllText(_oldList), CoralApi.Json) is { } old)
            {
                // Kept until the database has it: a start that can't save it reads it again
                if (Save(old) is null) File.Delete(_oldList);
                return old;
            }
        }
        catch (Exception e) when (IsDiskError(e) || e is JsonException or SqliteException)
        {
            Console.Error.WriteLine($"[Downloads] couldn't read the list: {e.Message}");
            // Damaged: put aside, or no list could be saved again
            if (e is JsonException or SqliteException { SqliteErrorCode: 11 or 26 }) // SQLITE_CORRUPT, SQLITE_NOTADB
                PutAside();
        }
        return new DownloadIndex([]);
    }

    private void PutAside()
    {
        try
        {
            if (File.Exists(_databaseFile)) File.Move(_databaseFile, Path.Combine(directory, "downloads.broken.db"), overwrite: true);
        }
        catch (Exception e) when (IsDiskError(e))
        {
            Console.Error.WriteLine($"[Downloads] couldn't put the damaged list aside: {e.Message}");
        }
    }

    /// <returns>Why the list couldn't be saved, or null.</returns>
    public virtual string? Save(DownloadIndex index)
    {
        try
        {
            Directory.CreateDirectory(directory);
            _database.Save(index);
            return null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Downloads] couldn't save the list: {e.Message}");
            return e is SqliteException { SqliteErrorCode: 13 } /* SQLITE_FULL */ ? "This computer is out of space." : e.Message;
        }
    }

    // MARK: The folder

    /// <summary>The names in the folder; null when it can't be read (an unplugged drive, no permission).</summary>
    public virtual HashSet<string>? Names(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) return Directory.EnumerateFiles(folder).Select(f => Path.GetFileName(f)).ToHashSet();
        }
        catch (Exception e) when (IsDiskError(e))
        {
            Console.Error.WriteLine($"[Downloads] can't read {folder}: {e.Message}");
        }
        return null;
    }

    /// <summary>Whether <paramref name="folder"/> exists (or can be made) and takes a file; the reason when not.</summary>
    /// <param name="create">Make the folder when it isn't there: the default, or a folder being moved to; never a chosen
    /// folder that has gone (a deleted folder or an unplugged drive says so instead of turning up again empty).</param>
    public virtual string? Unwritable(string folder, bool create = true)
    {
        try
        {
            if (!create && !Directory.Exists(folder)) return "The folder isn’t there.";
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".coral-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return null;
        }
        catch (Exception e) when (IsDiskError(e) || e is NotSupportedException or ArgumentException)
        {
            return e.Message;
        }
    }

    private const string CheckName = ".coral-check-";

    /// <summary>
    /// Whether two paths are one folder (a link, a network drive's letter), and whether a rename is enough between them. A
    /// small empty folder in <paramref name="to"/> tells: it shows up in the other one, or can be moved there.
    /// </summary>
    public virtual FolderCheck Check(string from, string to)
    {
        try
        {
            // A folder that is gone isn't made again.
            if (!Directory.Exists(from) || !Directory.Exists(to)) return FolderCheck.Unknown;
            // What a crash left.
            foreach (var old in new[] { from, to }.SelectMany(f => Directory.GetDirectories(f, CheckName + "*"))) Directory.Delete(old);
            var name = CheckName + Guid.NewGuid().ToString("N");
            string here = Path.Combine(to, name), there = Path.Combine(from, name);
            Directory.CreateDirectory(here);
            try
            {
                if (Directory.Exists(there)) return FolderCheck.SameFolder;
                try { Directory.Move(here, there); }
                catch (Exception e) when (IsDiskError(e))
                {
                    Console.Error.WriteLine($"[Downloads] {to} is on another drive than {from}: {e.Message}");
                    return FolderCheck.OtherDrive;
                }
                return FolderCheck.SameDrive;
            }
            finally
            {
                if (Directory.Exists(here)) Directory.Delete(here);
                if (Directory.Exists(there)) Directory.Delete(there);
            }
        }
        catch (Exception e) when (IsDiskError(e))
        {
            Console.Error.WriteLine($"[Downloads] can't check {from} and {to}: {e.Message}");
            return FolderCheck.Unknown;
        }
    }

    private bool _spaceLogged;

    /// <summary>The drive the folder is on; null when nobody can tell.</summary>
    public virtual DriveSpace? Space(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            // On macOS the data volume is where home lives; "/" reports the sealed system volume.
            if (OperatingSystem.IsMacOS() && root == "/" && Directory.Exists("/System/Volumes/Data")) root = "/System/Volumes/Data";
            if (root is null) return null;
            var drive = new DriveInfo(root);
            return new DriveSpace(drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception e) when (IsDiskError(e) || e is ArgumentException)
        {
            // Once: the worker asks after every change.
            if (!_spaceLogged) Console.Error.WriteLine($"[Downloads] free space of {folder}: {e.Message}");
            _spaceLogged = true;
            return null;
        }
    }

    // MARK: One file

    /// <summary>
    /// Whether the container (the file's extension, which the server sends) is letters and digits only: a path in it
    /// would lead out of the download folder. Null: the server hasn't planned the track yet.
    /// </summary>
    public static bool IsContainer(string? container) =>
        container is null || container.Length is > 0 and <= 16 && container.All(char.IsAsciiLetterOrDigit);

    /// <summary>The file's size; 0 when it can't be read.</summary>
    public virtual long Length(string path)
    {
        try { return new FileInfo(path) is { Exists: true } f ? f.Length : 0; }
        catch (Exception e) when (IsDiskError(e))
        {
            Console.Error.WriteLine($"[Downloads] size of {path}: {e.Message}");
            return 0;
        }
    }

    /// <summary>Opens a new .part file for the bytes of a download.</summary>
    public virtual Stream Create(string part) => File.Create(part);

    /// <summary>Moves a file to its place, over an older one.</summary>
    public virtual void Move(string from, string to) => File.Move(from, to, overwrite: true);

    /// <summary>Copies a file of the user's downloads, with its time, to a .part file. When it ends, the bytes are on the drive.</summary>
    public virtual async Task Copy(string from, string part, CancellationToken stop)
    {
        if (new FileInfo(from).LinkTarget is not null) throw new IOException("It is a link.");
        await using (var source = File.OpenRead(from))
        await using (var target = File.Create(part))
        {
            await source.CopyToAsync(target, stop);
            target.Flush(flushToDisk: true);
        }
        SetTime(part, File.GetLastWriteTimeUtc(from));
    }

    /// <summary>
    /// Gives a saved original the time of the server's file: with its size it tells whether the server's file changed since.
    /// A drive that refuses costs only another fetch.
    /// </summary>
    public void SetTime(string path, DateTime utc)
    {
        try { File.SetLastWriteTimeUtc(path, utc); }
        catch (Exception e) when (IsDiskError(e) || e is ArgumentException) { Console.Error.WriteLine($"[Downloads] time of {path}: {e.Message}"); }
    }

    /// <summary>For tests: how one file is deleted.</summary>
    public Func<string, string?> DeleteFile { get; set; } = Delete;

    /// <summary>Deletes a download (<see cref="Delete"/>). It never throws: whatever went wrong is a reason to try again later.</summary>
    public virtual string? Remove(string path)
    {
        try { return DeleteFile(path); }
        catch (Exception e) { return e.ToString(); }
    }

    /// <summary>
    /// Deletes a download. A link, a folder and any other name are left alone.
    /// </summary>
    /// <returns>Null when nothing is left to do, else why to try again later (a file in use, no permission, or its folder is away).</returns>
    public static string? Delete(string path)
    {
        if (!OwnName().IsMatch(Path.GetFileName(path))) return null;
        try
        {
            if (new FileInfo(path).LinkTarget is not null || Directory.Exists(path)) return null;
            // No error when the file is gone already; DirectoryNotFoundException when its folder is.
            File.Delete(path);
            return null;
        }
        catch (Exception e) when (IsDiskError(e))
        {
            return e.Message;
        }
    }
}
