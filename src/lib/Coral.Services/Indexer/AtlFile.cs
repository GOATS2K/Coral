using System.Reflection;
using ATL;
using ATL.AudioData;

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

    /// <summary>The file read as <c>new ATL.Track(path)</c> would read it, with whole reads; no file stays open.</summary>
    public static Track Read(string path) => Read(path, new WholeReadFile(path));

    /// <summary>
    /// Reads the file and uses the track, then closes the file again: a property ATL reads late (pictures, some fields)
    /// opens it again, and on Windows a file left open can't be moved or deleted.
    /// </summary>
    public static T Read<T>(string path, Func<Track, T> use)
    {
        var file = new WholeReadFile(path);
        try
        {
            return use(Read(path, file));
        }
        finally
        {
            file.Release();
        }
    }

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
        // ATL caught the stream's own error. Its read by path below would never end
        if (file.IsReadInCircles)
            throw new InvalidDataException($"{path} is damaged, or in a form Coral can't read.");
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

    /// <summary>A track of this path without any tags: the file isn't opened. For tags that come from the database.</summary>
    public static Track Unread(string path)
    {
        var track = new Track { AdditionalFields = new Dictionary<string, string>() };
        SetPath(track, path);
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

    // ATL keeps a track's date only as a DateTime ("2021" and "2021-05" both come out as a 1st), and its tag reader
    // and the text it read are not public. These read the date's text as the file has it.
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? FileIOField = typeof(Track).GetField("fileIO", Hidden);
    private static readonly FieldInfo? TagDataField = typeof(MetaDataHolder).GetField("tagData", Hidden);

    /// <summary>
    /// The text of the first date tag of the track ("2021-05-14", "20210514", "2021"), else null. ID3v2.3
    /// keeps the year and the day apart (TYER, TDAT): they come as "2021-05-14". Null too when ATL no longer has the
    /// members this reads: <see cref="DateTextReadable"/> then says false.
    /// </summary>
    public static string? DateText(Track track) =>
        DateOverrides.TryGetValue(track, out var date)
            ? (date.Length == 0 ? null : date)
            : TagReaders(track).Select(DateText).FirstOrDefault(text => text != null);

    /// <summary>
    /// A date changed only in Coral (the tag editor), as typed ("2021-05-14"; empty: removed), for a track as the scan
    /// read it: <see cref="DateText(Track)"/> gives it in place of the file's (Tagging.AtlOverrides sets it).
    /// </summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Track, string> DateOverrides = new();

    private static string? DateText(MetaDataHolder tag)
    {
        if (TagDataField?.GetValue(tag) is not TagData data)
            return null;
        var date = FirstValue(data[TagData.Field.RECORDING_DATE]);
        if (!string.IsNullOrWhiteSpace(date))
            return date.Trim();
        var year = FirstValue(data[TagData.Field.RECORDING_YEAR])?.Trim();
        if (string.IsNullOrEmpty(year))
            return null;
        // TDAT is "DDMM"
        var dayMonth = FirstValue(data[TagData.Field.RECORDING_DAYMONTH])?.Trim();
        return dayMonth is { Length: 4 } ? $"{year}-{dayMonth[2..]}-{dayMonth[..2]}" : year;
    }

    /// <summary>Whether this ATL still has what <see cref="DateText(Track)"/> reads (a test guards it on upgrades).</summary>
    public static bool DateTextReadable => FileIOField != null && TagDataField != null;

    /// <summary>The track's tags, in the order ATL looks in them: its only tag, or each of several.</summary>
    private static IEnumerable<MetaDataHolder> TagReaders(Track track)
    {
        var fileIO = FileIOField?.GetValue(track);
        if (fileIO?.GetType().GetProperty("Metadata")?.GetValue(fileIO) is not IMetaDataIO metadata)
            return [];
        if (metadata is MetaDataHolder single)
            return [single];
        // Several tags (an MP3 with ID3v2 and APE, a WAV with INFO and ID3v2)
        var readers = metadata.GetType().GetField("metaReaders", Hidden)?.GetValue(metadata) as IEnumerable<IMetaDataIO>;
        return readers?.OfType<MetaDataHolder>() ?? [];
    }

    /// <summary>Whether the file has a title of its own: ATL gives an untitled track its file name.</summary>
    public static bool HasTitle(Track track) => TagReaders(track).Any(tag => !string.IsNullOrWhiteSpace(tag.Title));

    /// <summary>The first of the values ATL joined into one text (a tag written twice).</summary>
    private static string? FirstValue(string? value) => value?.Split('\u02f5')[0];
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
    private long _wentBackTo;
    private int _timesBack;

    /// <summary>
    /// ATL went back to the same place 1,000 times in a row, so it would never finish (7.22 does this in an MP4 whose
    /// mdat has size 0, "to the end of the file"). Going back then fails, which ends its loop.
    /// </summary>
    internal bool IsReadInCircles { get; private set; }

    private void Moving(long from, long to)
    {
        if (to >= from) return;
        _timesBack = to == _wentBackTo ? _timesBack + 1 : 1;
        _wentBackTo = to;
        if (_timesBack < 1000) return;
        IsReadInCircles = true;
        throw new InvalidDataException($"Reading {_path} doesn't end.");
    }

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
        var from = Opened.Position;
        var to = Opened.Seek(offset, origin);
        Moving(from, to);
        return to;
    }

    public override long Position
    {
        get => _file?.Position ?? _position;
        set
        {
            if (_file == null)
                _position = value;
            else
                Seek(value, SeekOrigin.Begin);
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
