namespace Coral.Services.Tagging;

/// <summary>
/// A file type whose tags Coral writes itself. A format reads the text tags, other apps' data and pictures, and
/// writes a new file with only the changes: every part it doesn't change is copied byte for byte.
/// </summary>
internal interface ITagFormat
{
    string Name { get; }

    /// <exception cref="UnsupportedTagFormatException">The file has a form Coral can't write safely.</exception>
    FileTags Read(Stream stream);

    /// <summary>
    /// The value as the file gives it back after a write ("01" is "1" in a format that stores numbers), or null when that
    /// is no tag at all.
    /// </summary>
    /// <exception cref="TagValueException">The format can't hold the value.</exception>
    string? StoredAs(string key, string value) => value;

    /// <summary>Writes <paramref name="source"/> with the changes to <paramref name="target"/> (empty, at 0).</summary>
    void Write(Stream source, Stream target, TagChanges changes);

    /// <summary>Whether the audio of the two files is the same, byte for byte.</summary>
    bool SameAudio(Stream a, Stream b);

    /// <summary>The file's whole tag as stored (every block, frame or comment line and picture), for Undo.</summary>
    byte[] Snapshot(Stream stream);

    /// <summary>Writes <paramref name="source"/> with the tag of a <see cref="Snapshot"/> in place of its own.</summary>
    void Restore(Stream source, Stream target, byte[] snapshot);

    /// <summary>A SHA-256 of the audio's bytes (the part no tag change touches): Undo puts a tag back only while it matches.</summary>
    string AudioDigest(Stream stream);

    /// <summary>The audio's length for a file ATL gives a wrong one for; null when ATL's is right.</summary>
    double? LengthMs(Stream stream) => null;
}

/// <summary>A file Coral reads but can't write safely: a format left out, or a form of one it doesn't write.</summary>
public class UnsupportedTagFormatException(string message) : Exception(message);

/// <summary>A value the file's format can't hold. The message is the line the user sees.</summary>
public class TagValueException(string message) : Exception(message);

/// <summary>The formats Coral writes, by file type.</summary>
internal static class TagFormats
{
    /// <summary>The format for a file, or null for a type Coral doesn't write (wma and others).</summary>
    public static ITagFormat? For(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".flac" => new FlacFile(),
        ".mp3" => new Mp3File(),
        ".ogg" or ".oga" or ".opus" => new OggFile(),
        ".wav" => new ChunkFile(aiff: false),
        ".aif" or ".aiff" => new ChunkFile(aiff: true),
        ".m4a" or ".mp4" or ".alac" => new Mp4File(),
        _ => null,
    };

    /// <summary>Whether Coral writes this type of file at all.</summary>
    public static bool Writes(string path) => For(path) != null;
}

/// <summary>How much room a tag may keep empty after a save.</summary>
internal static class TagSpace
{
    /// <summary>Space a save freed (a removed long tag) is given back when it is over 1 MB.</summary>
    public const int GiveBackOver = 1024 * 1024;
}

internal static class StreamCompare
{
    public static string Digest(Stream stream, long start, long end)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        stream.Position = start;
        var buffer = new byte[81920];
        var left = end - start;
        while (left > 0)
        {
            var n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (n == 0)
                throw new EndOfStreamException();
            sha.AppendData(buffer, 0, n);
            left -= n;
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>Whether a from <paramref name="aStart"/> to <paramref name="aEnd"/> equals b's range, byte for byte.</summary>
    public static bool SameRange(Stream a, long aStart, long aEnd, Stream b, long bStart, long bEnd)
    {
        if (aEnd - aStart != bEnd - bStart)
            return false;
        a.Position = aStart;
        b.Position = bStart;
        var left = aEnd - aStart;
        var x = new byte[81920];
        var y = new byte[81920];
        while (left > 0)
        {
            var n = (int)Math.Min(x.Length, left);
            a.ReadExactly(x, 0, n);
            b.ReadExactly(y, 0, n);
            if (!x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n)))
                return false;
            left -= n;
        }
        return true;
    }

    public static bool SameTail(Stream a, long aStart, Stream b, long bStart) =>
        SameRange(a, aStart, a.Length, b, bStart, b.Length);
}
