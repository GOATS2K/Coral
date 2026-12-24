using System.Text.Json;
using Coral.Services.Indexer;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Tagging;

/// <summary>Why a file was not written. The editor shows each with its own line.</summary>
public enum TagWriteOutcome
{
    Written,
    /// <summary>Playing, or held open by another app: written later.</summary>
    InUse,
    ReadOnly,
    DriveGone,
    FormatLeftOut,
    ChangedSince,
    CheckFailed,
    /// <summary>Coral may not make files in the file's folder (permissions): its copy can't be made.</summary>
    NoAccess,
}

public record TagWriteResult(TagWriteOutcome Outcome, string? Detail = null)
{
    public static readonly TagWriteResult Written = new(TagWriteOutcome.Written);
    public bool Ok => Outcome == TagWriteOutcome.Written;
}

/// <summary>A file's size and time of last write: when either differs, the file changed.</summary>
public record FileStamp(long Length, DateTime LastWriteUtc)
{
    public static FileStamp Of(string path)
    {
        var info = new FileInfo(path);
        return new FileStamp(info.Length, info.LastWriteTimeUtc);
    }
}

/// <summary>The steps of a write, for tests that stop it as a power cut would.</summary>
internal enum TagWriteStep { Copy, Write, Verify, Swap }

/// <summary>
/// Writes tags to one file without ever damaging it. The changes go into a copy in the same folder; the copy is read
/// again and checked (the changed tags have their new values, every other tag, picture and other app's data is byte
/// for byte as before, the audio is the same bytes, and ATL reads the same audio); only then does the copy take the
/// file's place, in one rename. Until that rename the file is never opened for writing. A copy left by a power cut
/// is named in the journal and removed at the next start (<see cref="CleanUpLeftovers"/>).
/// </summary>
public class TagWriter(string journalDirectory, ILogger<TagWriter> logger)
{
    public const string TempSuffix = ".coral-tmp";

    /// <summary>Tests: returns true to stop at a step as a power cut would, leaving everything as it is.</summary>
    internal Func<TagWriteStep, bool>? PullPlugAt { get; set; }

    /// <summary>Tests: changes the copy after it is written, as a bad write would.</summary>
    internal Action<string>? DamageCopy { get; set; }

    /// <summary>The tags, other apps' data and pictures of a file, or null for a type Coral doesn't write.</summary>
    /// <exception cref="UnsupportedTagFormatException">A form of the type Coral doesn't write.</exception>
    public static FileTags? Read(string path)
    {
        var format = TagFormats.For(path);
        if (format == null)
            return null;
        using var stream = OpenRead(path);
        return format.Read(stream);
    }

    /// <summary>Whether a temporary copy of a write (the scanner and the watcher skip these).</summary>
    public static bool IsTempFile(string path) => path.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase);

    public Task<TagWriteResult> WriteAsync(string path, TagChanges changes, FileStamp? expected, CancellationToken cancellationToken)
    {
        changes = Normalize(changes);
        return WriteCoreAsync(path, expected, (format, source, copy) => format.Write(source, copy, changes),
            (format, original, temp) => VerifyAsync(path, temp, format, original, changes, cancellationToken), cancellationToken);
    }

    /// <summary>The file's whole tag as stored, for Undo; null for a type Coral doesn't write.</summary>
    /// <exception cref="UnsupportedTagFormatException">A form of the type Coral doesn't write.</exception>
    public static byte[]? Snapshot(string path)
    {
        var format = TagFormats.For(path);
        if (format == null)
            return null;
        using var stream = OpenRead(path);
        return format.Snapshot(stream);
    }

    /// <summary>The digest of the file's audio bytes (see <see cref="ITagFormat.AudioDigest"/>).</summary>
    public static string AudioDigest(string path)
    {
        var format = TagFormats.For(path) ?? throw new UnsupportedTagFormatException("Coral does not write this type of file.");
        using var stream = OpenRead(path);
        return format.AudioDigest(stream);
    }

    /// <summary>
    /// Undo: puts back the tag a <see cref="Snapshot"/> kept, byte for byte, through the same safe write. The check:
    /// the copy's tag is exactly the snapshot, and its audio is the file's.
    /// </summary>
    public Task<TagWriteResult> RestoreAsync(string path, byte[] snapshot, FileStamp? expected, CancellationToken cancellationToken) =>
        WriteCoreAsync(path, expected, (format, source, copy) => format.Restore(source, copy, snapshot),
            async (format, _, temp) =>
            {
                await using (var copy = OpenRead(temp))
                await using (var source = OpenRead(path))
                {
                    if (!format.SameAudio(source, copy))
                        return "the audio bytes differ";
                    if (!format.Snapshot(copy).AsSpan().SequenceEqual(snapshot))
                        return "the tag is not the one kept";
                }
                return await OtherReaders(path, temp, null, cancellationToken);
            }, cancellationToken);

    private async Task<TagWriteResult> WriteCoreAsync(string path, FileStamp? expected, Action<ITagFormat, Stream, Stream> write,
        Func<ITagFormat, FileTags, string, Task<string?>> verify, CancellationToken cancellationToken)
    {
        var check = Check(path, expected);
        if (check != null)
            return check;
        var format = TagFormats.For(path)!;

        var folder = Path.GetDirectoryName(path)!;
        // A short name of its own: a file whose name has the most a name may have still gets its copy
        var temp = Path.Combine(folder, $".coral-{Guid.NewGuid().ToString("N")[..12]}{TempSuffix}");
        var journal = Path.Combine(journalDirectory, $"{Guid.NewGuid():N}.json");
        var before = FileStamp.Of(path);
        var swapping = false;
        try
        {
            if (PullPlugAt?.Invoke(TagWriteStep.Copy) == true)
                return new TagWriteResult(TagWriteOutcome.CheckFailed, "stopped");
            Directory.CreateDirectory(journalDirectory);
            await File.WriteAllTextAsync(journal, JsonSerializer.Serialize(new JournalEntry(temp)), cancellationToken);

            FileTags original;
            // Windows and macOS keep more than the bytes: alternate data streams, extended attributes. The system's
            // own copy takes them along, and the new bytes then replace only the copy's data
            if (KeepsStreams)
                File.Copy(path, temp);
            await using (var source = OpenRead(path))
            await using (var copy = new FileStream(temp, KeepsStreams ? FileMode.Truncate : FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                original = format.Read(source);
                if (PullPlugAt?.Invoke(TagWriteStep.Write) == true)
                    return new TagWriteResult(TagWriteOutcome.CheckFailed, "stopped");
                write(format, source, copy);
                copy.Flush(flushToDisk: true);
            }
            DamageCopy?.Invoke(temp);

            if (PullPlugAt?.Invoke(TagWriteStep.Verify) == true)
                return new TagWriteResult(TagWriteOutcome.CheckFailed, "stopped");
            var problem = await verify(format, original, temp);
            if (problem != null)
            {
                logger.LogWarning("The check of a new copy of {Path} failed, the file is not changed: {Problem}", path, problem);
                Delete(temp, journal);
                return new TagWriteResult(TagWriteOutcome.CheckFailed, problem);
            }

            if (PullPlugAt?.Invoke(TagWriteStep.Swap) == true)
                return new TagWriteResult(TagWriteOutcome.CheckFailed, "stopped");
            if (FileStamp.Of(path) != before)
            {
                Delete(temp, journal);
                return new TagWriteResult(TagWriteOutcome.ChangedSince);
            }
            swapping = true;
            KeepPermissions(path, temp);
            KeepCreationTime(path, temp);
            File.Move(temp, path, overwrite: true);
            File.Delete(journal);
            return TagWriteResult.Written;
        }
        catch (UnsupportedTagFormatException e)
        {
            Delete(temp, journal);
            return new TagWriteResult(TagWriteOutcome.FormatLeftOut, e.Message);
        }
        catch (UnauthorizedAccessException e)
        {
            Delete(temp, journal);
            // Before the swap, the copy couldn't be made: Coral may not make files in the folder, an error at once.
            // At the swap, Windows refuses to replace a file another program has open with ordinary sharing (ffmpeg,
            // a player): it waits. Read-only is only what the file says it is
            if (!swapping)
                return new TagWriteResult(TagWriteOutcome.NoAccess, e.Message);
            if (OperatingSystem.IsWindows() && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) == 0)
                return new TagWriteResult(TagWriteOutcome.InUse, e.Message);
            return new TagWriteResult(TagWriteOutcome.ReadOnly, e.Message);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            Delete(temp, journal);
            if (!Directory.Exists(folder))
                return new TagWriteResult(TagWriteOutcome.DriveGone);
            if (e is IOException && IsSharingViolation(e))
                return new TagWriteResult(TagWriteOutcome.InUse);
            logger.LogWarning(e, "Coral could not write the tags of {Path}", path);
            return new TagWriteResult(TagWriteOutcome.CheckFailed, e.Message);
        }
    }

    private record JournalEntry(string Temp);

    private sealed record AtlSeen(int Format, double DurationMs, string Title);

    /// <summary>Removes the copies of writes a power cut or crash stopped. At startup, before any write.</summary>
    public void CleanUpLeftovers()
    {
        if (!Directory.Exists(journalDirectory))
            return;
        foreach (var journal in Directory.EnumerateFiles(journalDirectory, "*.json"))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(journal));
                if (entry != null && IsTempFile(entry.Temp) && File.Exists(entry.Temp))
                {
                    File.Delete(entry.Temp);
                    logger.LogInformation("Removed the copy of a write that did not finish: {Path}", entry.Temp);
                }
                File.Delete(journal);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                logger.LogWarning(e, "Coral could not remove the copy named in {Journal}", journal);
            }
        }
    }

    /// <summary>Empty values remove the tag, as null does; names are Coral's keys.</summary>
    private static TagChanges Normalize(TagChanges changes) =>
        changes with
        {
            Tags = changes.Tags.ToDictionary(c => TagKeys.Normalize(c.Key), c => string.IsNullOrWhiteSpace(c.Value) ? null : c.Value),
        };

    /// <summary>Why Coral can't write the file now, or null when it can (read-only, a format left out, a drive gone).</summary>
    public static TagWriteOutcome? CannotWrite(string path) => Check(path, null)?.Outcome is { } outcome and not TagWriteOutcome.InUse ? outcome : null;

    private static TagWriteResult? Check(string path, FileStamp? expected)
    {
        var folder = Path.GetDirectoryName(path);
        if (folder == null || !Directory.Exists(folder))
            return new TagWriteResult(TagWriteOutcome.DriveGone);
        if (!File.Exists(path))
            return new TagWriteResult(TagWriteOutcome.ChangedSince, "The file is gone.");
        if (!TagFormats.Writes(path))
            return new TagWriteResult(TagWriteOutcome.FormatLeftOut);
        if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
            return new TagWriteResult(TagWriteOutcome.ReadOnly);
        if (expected != null && FileStamp.Of(path) != expected)
            return new TagWriteResult(TagWriteOutcome.ChangedSince);
        try
        {
            // Opened for writing only to learn whether it can be: the rename needs the same rights
            using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        }
        catch (UnauthorizedAccessException)
        {
            return new TagWriteResult(TagWriteOutcome.ReadOnly);
        }
        catch (IOException e) when (IsSharingViolation(e))
        {
            return new TagWriteResult(TagWriteOutcome.InUse);
        }
        catch (IOException)
        {
            // A read-only drive or share (EROFS) can't be opened for writing either
            return new TagWriteResult(TagWriteOutcome.ReadOnly);
        }
        return null;
    }

    /// <summary>
    /// A file another program holds: ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33) on Windows; elsewhere the
    /// lock .NET takes for FileShare.None, which fails with EWOULDBLOCK (11 on Linux, 35 on macOS).
    /// </summary>
    public static bool IsInUse(IOException e) =>
        OperatingSystem.IsWindows() ? (e.HResult & 0xFFFF) is 32 or 33 : e.HResult is 11 or 35;

    // ERROR_SHARING_VIOLATION (32) and ERROR_LOCK_VIOLATION (33), as HRESULTs: only Windows locks a file in use
    private static bool IsSharingViolation(Exception e) => OperatingSystem.IsWindows() && (e.HResult & 0xFFFF) is 32 or 33;

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);

    /// <summary>Whether the system keeps a file's other streams or attributes, which a plain new file would lose.</summary>
    private static bool KeepsStreams => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>The file keeps the date it was made. Linux has no way to set it, so there it is the swap's.</summary>
    private static void KeepCreationTime(string path, string temp)
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            File.SetCreationTimeUtc(temp, File.GetCreationTimeUtc(path));
    }

    /// <summary>The copy gets the file's own permissions: its mode, or on Windows its attributes and access rules.</summary>
    private void KeepPermissions(string path, string temp)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
            return;
        }
        File.SetAttributes(temp, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        try
        {
            // A new file takes its folder's rules; the file's own ones (also ones it doesn't inherit) go along
            new FileInfo(temp).SetAccessControl(new FileInfo(path).GetAccessControl(System.Security.AccessControl.AccessControlSections.Access));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or InvalidOperationException or System.Security.Principal.IdentityNotMappedException)
        {
            logger.LogWarning(e, "Coral could not give the new copy of {Path} its access rules", path);
        }
    }

    private void Delete(string temp, string journal)
    {
        try
        {
            if (File.Exists(temp))
                File.Delete(temp);
            if (File.Exists(journal))
                File.Delete(journal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Coral could not remove its copy {Path}", temp);
        }
    }

    /// <summary>What is wrong with the copy, or null when it is right.</summary>
    private async Task<string?> VerifyAsync(string path, string temp, ITagFormat format, FileTags original,
        TagChanges changes, CancellationToken cancellationToken)
    {
        FileTags written;
        await using (var copy = OpenRead(temp))
        await using (var source = OpenRead(path))
        {
            written = format.Read(copy);
            if (!format.SameAudio(source, copy))
                return "the audio bytes differ";
        }

        var expected = Expected(original.Tags, changes.Tags);
        var actual = written.Tags.ToDictionary(t => t.Key, t => t.Value);
        foreach (var key in expected.Keys.Union(actual.Keys))
        {
            expected.TryGetValue(key, out var want);
            actual.TryGetValue(key, out var got);
            if (want != got)
                return $"the tag {key} is \"{got}\", not \"{want}\"";
        }

        if (!SameAppData(original.AppData, written.AppData))
            return "other apps' data differs";
        var pictureProblem = PictureProblem(original.Pictures, written.Pictures, changes.Cover);
        if (pictureProblem != null)
            return pictureProblem;

        return await OtherReaders(path, temp, expected.TryGetValue(TagKeys.Title, out var title) ? title : null, cancellationToken);
    }

    /// <summary>
    /// A reader other than Coral's own: ATL, which the scan uses, reads the copy as the same audio (and the new title).
    /// The audio bytes are compared before this, so nothing needs to be decoded.
    /// </summary>
    private static Task<string?> OtherReaders(string path, string temp, string? title, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Each read closes its file again before the swap: Windows can't move a file that is open
        var atlBefore = AtlFile.Read(path, t => new AtlSeen(t.AudioFormat.MainID, t.DurationMs, t.Title));
        var atlAfter = AtlFile.Read(temp, t => new AtlSeen(t.AudioFormat.MainID, t.DurationMs, t.Title));
        if (atlAfter.Format != atlBefore.Format || Math.Abs(atlAfter.DurationMs - atlBefore.DurationMs) > 1)
            return Task.FromResult<string?>("ATL reads the copy as other audio");
        // ATL trims a title's spaces at its ends
        if (title != null && !title.Contains(';') && atlAfter.Title.Trim() != title.Trim())
            return Task.FromResult<string?>("ATL reads another title");
        return Task.FromResult<string?>(null);
    }

    /// <summary>The tags the copy must have: the old ones with the changes.</summary>
    internal static Dictionary<string, string> Expected(IReadOnlyList<TagEntry> tags, IReadOnlyDictionary<string, string?> changes)
    {
        var result = tags.ToDictionary(t => t.Key, t => t.Value);
        foreach (var (key, value) in changes)
        {
            if (value == null)
                result.Remove(key);
            else
                result[key] = IsNumberKey(key) ? value.Trim() : value;
        }
        return result;
    }

    private static bool IsNumberKey(string key) => key is TagKeys.Track or TagKeys.TrackTotal or TagKeys.Disc or TagKeys.DiscTotal;

    private static bool SameAppData(IReadOnlyList<AppDataEntry> a, IReadOnlyList<AppDataEntry> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Name == p.Second.Name && p.First.Data.AsSpan().SequenceEqual(p.Second.Data));

    private static string? PictureProblem(IReadOnlyList<FilePicture> before, IReadOnlyList<FilePicture> after, CoverChange? cover)
    {
        static bool Same(FilePicture x, FilePicture y) =>
            x.Type == y.Type && x.Mime == y.Mime && x.Description == y.Description && x.Data.AsSpan().SequenceEqual(y.Data);

        var keep = before.ToList();
        if (cover != null)
        {
            foreach (var i in FlacPicture.CoverIndexes(before).OrderDescending())
                keep.RemoveAt(i);
        }
        var others = after.ToList();
        if (cover?.Picture is { } picture)
        {
            var added = others.FindIndex(p => p.Type == FlacPicture.FrontCover && p.Data.AsSpan().SequenceEqual(picture.Data));
            if (added < 0)
                return "the new cover is missing";
            others.RemoveAt(added);
        }
        return keep.Count == others.Count && keep.Zip(others).All(p => Same(p.First, p.Second)) ? null : "the pictures differ";
    }
}
