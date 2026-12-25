using System.Text.Json;
using System.Text.RegularExpressions;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>
/// The disk for downloads: downloads.json, and the files in the download folder. Only <see cref="DownloadWorker"/> and its
/// jobs call it, off the window's thread (and the store once, to read the list before the window shows). The folder can
/// hold other files too (the user picks it), so only a name Coral itself gives is ever deleted:
/// &lt;track id&gt;.&lt;container&gt;, and that with .part while it downloads.
/// </summary>
/// <param name="directory">The folder downloads.json is in.</param>
internal partial class DownloadFiles(string directory)
{
    private readonly string _index = Path.Combine(directory, "downloads.json");

    [GeneratedRegex(@"\A[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\.[A-Za-z0-9]{1,16}(\.part)?\z")]
    private static partial Regex OwnName();

    private static bool IsDiskError(Exception e) => e is IOException or UnauthorizedAccessException;

    // MARK: downloads.json

    public DownloadIndex Load()
    {
        try
        {
            if (File.Exists(_index) && JsonSerializer.Deserialize<DownloadIndex>(File.ReadAllText(_index), CoralApi.Json) is { } index) return index;
        }
        catch (Exception e) when (IsDiskError(e) || e is JsonException)
        {
            Console.Error.WriteLine($"[Downloads] couldn't read the index: {e.Message}");
        }
        return new DownloadIndex([]);
    }

    /// <returns>Why the list couldn't be saved, or null.</returns>
    public virtual string? Save(DownloadIndex index)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_index)!);
            // Written beside it, then moved into place: closing Coral during the write leaves the old list, never half a one.
            var next = _index + ".tmp";
            File.WriteAllText(next, JsonSerializer.Serialize(index, CoralApi.Json));
            File.Move(next, _index, overwrite: true);
            return null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Downloads] couldn't save the index: {e.Message}");
            return e is IOException io && VelopackUpdater.IsDiskFull(io) ? "This computer is out of space." : e.Message;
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
