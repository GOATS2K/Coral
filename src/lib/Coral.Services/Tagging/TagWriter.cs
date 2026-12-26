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
    /// <summary>The file's type can't hold a value; the detail is the line for the user.</summary>
    ValueLeftOut,
    ChangedSince,
    CheckFailed,
    /// <summary>Coral may not make files in the file's folder (permissions): its copy can't be made.</summary>
    NoAccess,
    /// <summary>Coral may not read the file (permissions).</summary>
    CannotRead,
    /// <summary>Another file has the new name; the detail is that name.</summary>
    NameTaken,
    /// <summary>Reached through a link out of the music folder.</summary>
    Outside,
    /// <summary>The new folder is on another drive (one mounted in the music folder): a move there would be a copy.</summary>
    OtherDrive,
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

/// <summary>
/// Writes tags to one file without ever damaging it. The changes go into a copy in the same folder; the copy is read
/// again and checked (the changed tags have their new values, every other tag, picture and other app's data is byte
/// for byte as before, the audio is the same bytes, and ATL reads the same audio); only then does the copy take the
/// file's place, in one rename. Until that rename the file is never opened for writing. The tag editor writes each of
/// these steps down first (<see cref="TagSteps"/>), so a copy a power cut left is removed at the next start.
/// </summary>
public class TagWriter(ILogger<TagWriter> logger)
{
    public const string TempSuffix = ".coral-tmp";

    /// <summary>Tests: changes the copy after it is written, as a bad write would.</summary>
    internal Action<string>? DamageCopy { get; set; }

    /// <summary>The tags, other apps' data and pictures of a file, or null for a type Coral doesn't write.</summary>
    /// <exception cref="UnsupportedTagFormatException">A form of the type Coral doesn't write.</exception>
    /// <exception cref="InvalidDataException">The tag is damaged.</exception>
    public static FileTags? Read(string path)
    {
        var format = TagFormats.For(path);
        if (format == null)
            return null;
        using var stream = OpenRead(path);
        try
        {
            return format.Read(stream);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or FormatException)
        {
            // A damaged picture or frame that ends early
            throw new InvalidDataException("The tag is damaged.", e);
        }
    }

    /// <summary>Whether a temporary copy of a write (the scanner and the watcher skip these).</summary>
    public static bool IsTempFile(string path) => path.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Writes the changes to the file in one go: its copy, then the swap. For tests and other programs' writes in tests;
    /// the tag editor makes the copy and swaps through <see cref="TagSteps"/>, which writes each step down first.
    /// </summary>
    public async Task<TagWriteResult> WriteAsync(string path, TagChanges changes, FileStamp? expected, CancellationToken cancellationToken)
    {
        var copy = CopyNameFor(path);
        var result = await WriteCopyAsync(path, copy, changes, expected, cancellationToken);
        if (!result.Ok)
            return result;
        try
        {
            Swap(copy, path);
            return result;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DeleteCopy(copy);
            return SwapFailed(e, path);
        }
    }

    /// <summary>
    /// Makes the file's copy with the changes, and checks it (see the class). The copy stays for the swap; a copy that
    /// fails its check, or a write that fails, leaves no copy.
    /// </summary>
    public Task<TagWriteResult> WriteCopyAsync(string path, string copy, TagChanges changes, FileStamp? expected, CancellationToken cancellationToken)
    {
        try
        {
            changes = Normalize(changes, TagFormats.For(path));
        }
        catch (TagValueException e)
        {
            return Task.FromResult(new TagWriteResult(TagWriteOutcome.ValueLeftOut, e.Message));
        }
        return WriteCopyCoreAsync(path, copy, expected, (format, source, target) => format.Write(source, target, changes),
            (format, original, temp) => VerifyAsync(path, temp, format, original, changes, cancellationToken));
    }

    /// <summary>A name for a file's copy in its own folder: short, so a file with the longest name still gets one.</summary>
    public static string CopyNameFor(string path) =>
        Path.Combine(Path.GetDirectoryName(path)!, $".coral-{Guid.NewGuid().ToString("N")[..12]}{TempSuffix}");

    /// <summary>The file's whole tag as stored, for Undo; null for a type Coral doesn't write.</summary>
    /// <exception cref="UnsupportedTagFormatException">A form of the type Coral doesn't write.</exception>
    /// <param name="typeOf">The file whose type it is (a copy's name has none of its own).</param>
    public static byte[]? Snapshot(string path, string? typeOf = null)
    {
        var format = TagFormats.For(typeOf ?? path);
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
    /// Undo: a copy of the file with the tag a <see cref="Snapshot"/> kept, byte for byte. The check: the copy's tag is
    /// exactly the snapshot, and its audio is the file's.
    /// </summary>
    public Task<TagWriteResult> RestoreCopyAsync(string path, string copy, byte[] snapshot, FileStamp? expected, CancellationToken cancellationToken) =>
        WriteCopyCoreAsync(path, copy, expected, (format, source, target) => format.Restore(source, target, snapshot),
            async (format, _, temp) =>
            {
                await using (var written = OpenRead(temp))
                await using (var source = OpenRead(path))
                {
                    if (!format.SameAudio(source, written))
                        return "the audio bytes differ";
                    if (!format.Snapshot(written).AsSpan().SequenceEqual(snapshot))
                        return "the tag is not the one kept";
                }
                return await OtherReaders(format, path, temp, null, cancellationToken);
            });

    private async Task<TagWriteResult> WriteCopyCoreAsync(string path, string temp, FileStamp? expected, Action<ITagFormat, Stream, Stream> write,
        Func<ITagFormat, FileTags, string, Task<string?>> verify)
    {
        var check = Check(path, expected);
        if (check != null)
            return check;
        var format = TagFormats.For(path)!;
        var folder = Path.GetDirectoryName(path)!;
        try
        {
            FileTags original;
            // Windows and macOS keep more than the bytes: alternate data streams, extended attributes. The system's
            // own copy takes them along, and the new bytes then replace only the copy's data
            if (KeepsStreams)
                File.Copy(path, temp);
            await using (var source = OpenRead(path))
            await using (var copy = new FileStream(temp, KeepsStreams ? FileMode.Truncate : FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                original = format.Read(source);
                write(format, source, copy);
                copy.Flush(flushToDisk: true);
            }
            DamageCopy?.Invoke(temp);

            var problem = await verify(format, original, temp);
            if (problem != null)
            {
                logger.LogWarning("The check of a new copy of {Path} failed, the file is not changed: {Problem}", path, problem);
                DeleteCopy(temp);
                return new TagWriteResult(TagWriteOutcome.CheckFailed, problem);
            }
            KeepPermissions(path, temp);
            KeepCreationTime(path, temp);
            return TagWriteResult.Written;
        }
        catch (UnsupportedTagFormatException e)
        {
            DeleteCopy(temp);
            return new TagWriteResult(TagWriteOutcome.FormatLeftOut, e.Message);
        }
        catch (UnauthorizedAccessException e)
        {
            // The copy couldn't be made: Coral may not make files in the folder, an error at once
            DeleteCopy(temp);
            return new TagWriteResult(TagWriteOutcome.NoAccess, e.Message);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            DeleteCopy(temp);
            if (!Directory.Exists(folder))
                return new TagWriteResult(TagWriteOutcome.DriveGone);
            if (e is IOException io && IsInUse(io))
                return new TagWriteResult(TagWriteOutcome.InUse);
            logger.LogWarning(e, "Coral could not write the tags of {Path}", path);
            return new TagWriteResult(TagWriteOutcome.CheckFailed, e.Message);
        }
    }

    /// <summary>The copy takes the file's place, in one rename.</summary>
    public static void Swap(string copy, string path) => File.Move(copy, path, overwrite: true);

    /// <summary>
    /// Why a swap failed. Windows refuses to replace a file another program has open with ordinary sharing (ffmpeg, a
    /// player): that waits. Read-only is only what the file says it is.
    /// </summary>
    public static TagWriteResult SwapFailed(Exception e, string path)
    {
        if (!Directory.Exists(Path.GetDirectoryName(path)))
            return new TagWriteResult(TagWriteOutcome.DriveGone);
        if (e is IOException io && IsInUse(io))
            return new TagWriteResult(TagWriteOutcome.InUse, e.Message);
        if (e is IOException drive && IsReadOnlyDrive(drive))
            return new TagWriteResult(TagWriteOutcome.ReadOnly, e.Message);
        if (e is UnauthorizedAccessException)
            return OperatingSystem.IsWindows() && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) == 0
                ? new TagWriteResult(TagWriteOutcome.InUse, e.Message)
                : new TagWriteResult(TagWriteOutcome.ReadOnly, e.Message);
        return new TagWriteResult(TagWriteOutcome.CheckFailed, e.Message);
    }

    /// <summary>Removes a copy Coral made; one that is gone already is fine.</summary>
    public void DeleteCopy(string copy)
    {
        try
        {
            if (IsTempFile(copy) && File.Exists(copy))
                File.Delete(copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(e, "Coral could not remove its copy {Path}", copy);
        }
    }

    private sealed record AtlSeen(int Format, double DurationMs, string Title);

    /// <summary>Empty values remove the tag, as null does; names are Coral's keys; values are as the format stores them.</summary>
    private static TagChanges Normalize(TagChanges changes, ITagFormat? format) =>
        changes with
        {
            Tags = changes.Tags.Select(c => new { Key = TagKeys.Normalize(c.Key), c.Value })
                .ToDictionary(c => c.Key, c => string.IsNullOrWhiteSpace(c.Value) ? null : format == null ? c.Value : format.StoredAs(c.Key, c.Value)),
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

    /// <summary>A read-only drive, share or Docker mount: ERROR_WRITE_PROTECT (19) on Windows, EROFS (30) on Linux and macOS.</summary>
    public static bool IsReadOnlyDrive(IOException e) =>
        OperatingSystem.IsWindows() ? (e.HResult & 0xFFFF) == 19 : e.HResult == 30;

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
            // The file's own rules, also a DENY rule and switched-off inheritance: a new security object filled from
            // the file's descriptor, so Windows writes all of it (one read from the file counts as unchanged and
            // writes nothing). The copy is never open to more people than the file was
            var own = new FileInfo(path).GetAccessControl(System.Security.AccessControl.AccessControlSections.Access);
            var rules = new System.Security.AccessControl.FileSecurity();
            rules.SetSecurityDescriptorBinaryForm(own.GetSecurityDescriptorBinaryForm(), System.Security.AccessControl.AccessControlSections.Access);
            new FileInfo(temp).SetAccessControl(rules);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or InvalidOperationException or System.Security.Principal.IdentityNotMappedException)
        {
            // Without them the copy could be open to more people: the save stops, the file is not changed
            logger.LogWarning(e, "Coral could not give the new copy of {Path} its access rules", path);
            throw new InvalidDataException("the copy can't get the file's access rules", e);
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
        // Every picture as before, with the new cover in the cover's place
        var pictures = changes.Cover is { } cover ? CoverPlace.Put(original.Pictures, p => p.Type, cover.Picture) : original.Pictures;
        if (!SamePictures(pictures, written.Pictures))
            return "the pictures differ";

        return await OtherReaders(format, path, temp, expected.TryGetValue(TagKeys.Title, out var title) ? title : null, cancellationToken, changes.Cover?.Picture);
    }

    /// <summary>
    /// A reader other than Coral's own: ATL, which the scan uses, reads the copy as the same audio (and the new title).
    /// The audio bytes are compared before this, so nothing needs to be decoded.
    /// </summary>
    private static Task<string?> OtherReaders(ITagFormat format, string path, string temp, string? title, CancellationToken cancellationToken,
        FilePicture? cover = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Each read closes its file again before the swap: Windows can't move a file that is open
        var atlBefore = AtlFile.Read(path, t => new AtlSeen(t.AudioFormat.MainID, t.DurationMs, t.Title));
        var atlAfter = AtlFile.Read(temp, t => new AtlSeen(t.AudioFormat.MainID, t.DurationMs, t.Title));
        if (atlAfter.Format != atlBefore.Format || Math.Abs(Length(temp, atlAfter) - Length(path, atlBefore)) > 1)
            return Task.FromResult<string?>("ATL reads the copy as other audio");
        // ATL trims a title's spaces at its ends
        if (title != null && !title.Contains(';') && atlAfter.Title.Trim() != title.Trim())
            return Task.FromResult<string?>("ATL reads another title");
        if (cover != null && AtlFile.Read(temp, t => AlbumArtworkSource.Picture(t)?.PictureData.AsSpan().SequenceEqual(cover.Data)) != true)
            return Task.FromResult<string?>("ATL reads another cover");
        return Task.FromResult<string?>(null);

        double Length(string file, AtlSeen seen)
        {
            using var stream = OpenRead(file);
            return format.LengthMs(stream) ?? seen.DurationMs;
        }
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

    private static bool SamePictures(IReadOnlyList<FilePicture> a, IReadOnlyList<FilePicture> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Type == p.Second.Type && p.First.Mime == p.Second.Mime
            && p.First.Description == p.Second.Description && p.First.Data.AsSpan().SequenceEqual(p.Second.Data));
}
