using System.Reflection;
using ATL;

namespace Coral.Services.Indexer;

/// <summary>
/// Reads a music file with ATL so that every read is whole. ATL's own reader (BufferedBinaryReader.Read, 7.22 and
/// 8.1) stops at the first short read, and a network, mounted or cloud drive may give a file in portions: ATL then
/// returns only the first part of a picture, and the cover is saved black below it. Every ATL read of a file goes
/// through <see cref="Read"/>.
/// </summary>
public static class AtlFile
{
    // ATL keeps no public way to give a stream-read track its path, and Coral uses Track.Path everywhere
    private static readonly Action<Track, string> SetPath =
        (typeof(Track).GetProperty(nameof(Track.Path))!.GetSetMethod(nonPublic: true)
         ?? throw new MissingMethodException("ATL's Track.Path has no setter")).CreateDelegate<Action<Track, string>>();

    // The stream a track reads, for Release after ATL's lazy picture read (ATL keeps it in a private field)
    private static readonly FieldInfo StreamField = typeof(Track).GetField("stream", BindingFlags.NonPublic | BindingFlags.Instance)
                                                    ?? throw new MissingFieldException("ATL's Track has no stream field");

    /// <summary>The file read as <c>new ATL.Track(path)</c> would read it, with whole reads; no file stays open.</summary>
    public static Track Read(string path) => Read(path, new WholeReadFile(path));

    /// <summary>The same, over another stream (tests give one that returns portions).</summary>
    internal static Track Read(string path, WholeReadFile file)
    {
        var extension = Path.GetExtension(path);
        var track = new Track(file, extension);
        if (NothingFound(track, extension) && file.Exists)
        {
            file.Position = 0;
            track = new Track(file, "");
        }
        file.Release();
        // A file ATL can't read at all (missing, not audio) has nothing to read whole. ATL's own read of it is kept:
        // a stream-read track of an unknown format has no MIME type, and its lazy picture read would throw
        if (track.AudioFormat.ID == Format.UNKNOWN_FORMAT.ID)
            return new Track(path);
        SetPath(track, path);
        // ATL names an untitled track after its file, but not when it reads a stream
        if (ATL.Settings.UseFileNameWhenNoTitle && string.IsNullOrEmpty(track.Title))
            track.Title = Path.GetFileNameWithoutExtension(path);
        return track;
    }

    /// <summary>
    /// Whether no reader for the extension read the file. ATL's path constructor then reads the content to find the
    /// format; with a stream it doesn't. When every reader fails, a stream-read track ends on ATL's dummy reader
    /// (unknown format), or, for an extension with two formats (.dsf: DSF, then PSF), on the second one.
    /// </summary>
    private static bool NothingFound(Track track, string extension)
    {
        if (track.AudioFormat.ID == Format.UNKNOWN_FORMAT.ID)
            return true;
        var formats = ATL.AudioData.AudioDataIOFactory.GetInstance().getFormatsFromPath(extension);
        return formats is { Count: > 1 } && track.AudioFormat.ID == formats[^1].ID;
    }

    /// <summary>Closes the file ATL opened again to read the track's pictures. It opens again when ATL reads more.</summary>
    public static void Release(Track track)
    {
        if (StreamField.GetValue(track) is WholeReadFile file)
            file.Release();
    }
}

/// <summary>
/// A read-only file whose Read returns the count asked for, or less only at the end of the file. The file opens on
/// first use with ATL's own options, so an error opening it happens inside ATL, which catches it as with a path.
/// <see cref="Release"/> closes it until the next read.
/// </summary>
public class WholeReadFile : Stream
{
    private readonly string _path;
    private readonly Func<string, Stream> _open;
    private Stream? _file;
    private long _position;

    public WholeReadFile(string path) : this(path, OpenAsAtlDoes)
    {
    }

    /// <param name="open">Opens the file (tests give a stream that returns portions).</param>
    internal WholeReadFile(string path, Func<string, Stream> open)
    {
        _path = path;
        _open = open;
    }

    private static Stream OpenAsAtlDoes(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, ATL.Settings.FileBufferSize, FileOptions.RandomAccess);

    internal bool Exists => File.Exists(_path);

    private Stream Opened
    {
        get
        {
            if (_file == null)
            {
                _file = _open(_path);
                _file.Position = _position;
            }
            return _file;
        }
    }

    /// <summary>Closes the file; the next read opens it again at the same position.</summary>
    public void Release()
    {
        if (_file == null)
            return;
        _position = _file.Position;
        _file.Dispose();
        _file = null;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var file = Opened;
        var total = 0;
        while (total < buffer.Length)
        {
            var read = file.Read(buffer[total..]);
            if (read == 0)
                break;
            total += read;
        }
        return total;
    }

    // Stream's own ReadByte reads through a new one-byte array; the file's is buffered (ATL reads many single bytes)
    public override int ReadByte() => Opened.ReadByte();

    public override long Seek(long offset, SeekOrigin origin)
    {
        if (_file == null && origin == SeekOrigin.Begin)
            return _position = offset;
        return Opened.Seek(offset, origin);
    }

    public override long Position
    {
        get => _file?.Position ?? _position;
        set
        {
            if (_file == null)
                _position = value;
            else
                _file.Position = value;
        }
    }

    public override long Length => Opened.Length;
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Release();
        base.Dispose(disposing);
    }
}
