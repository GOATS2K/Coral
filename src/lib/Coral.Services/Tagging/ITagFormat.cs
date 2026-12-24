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

    /// <summary>Writes <paramref name="source"/> with the changes to <paramref name="target"/> (empty, at 0).</summary>
    void Write(Stream source, Stream target, TagChanges changes);

    /// <summary>Whether the audio of the two files is the same, byte for byte.</summary>
    bool SameAudio(Stream a, Stream b);
}

/// <summary>A file Coral reads but can't write safely: a format left out, or a form of one it doesn't write.</summary>
public class UnsupportedTagFormatException(string message) : Exception(message);

/// <summary>The formats Coral writes, by file type.</summary>
internal static class TagFormats
{
    /// <summary>The format for a file, or null for a type Coral doesn't write (wav, aiff, m4a, wma and others).</summary>
    public static ITagFormat? For(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".flac" => new FlacFile(),
        ".mp3" => new Mp3File(),
        ".ogg" or ".oga" or ".opus" => new OggFile(),
        _ => null,
    };

    /// <summary>Whether Coral writes this type of file at all.</summary>
    public static bool Writes(string path) => For(path) != null;
}

internal static class StreamCompare
{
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
