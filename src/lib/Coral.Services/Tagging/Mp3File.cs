using System.Text;

namespace Coral.Services.Tagging;

/// <summary>ID3v2 names of Coral's keys, for one version (2, 3 or 4).</summary>
internal sealed class Id3Naming(int version) : TagNaming
{
    public int Version { get; } = version;

    private string F(string v22, string v23) => Version == 2 ? v22 : v23;
    private string Txxx(string description) => $"{F("TXX", "TXXX")}:{description}";

    public override IReadOnlyList<string> NamesOf(string key) => key switch
    {
        TagKeys.Title => [F("TT2", "TIT2")],
        TagKeys.Artist => [F("TP1", "TPE1")],
        TagKeys.Album => [F("TAL", "TALB")],
        TagKeys.AlbumArtist => [F("TP2", "TPE2")],
        TagKeys.Date => [Version == 4 ? "TDRC" : F("TYE", "TYER")],
        TagKeys.Genre => [F("TCO", "TCON")],
        TagKeys.Label => [F("TPB", "TPUB"), Txxx("LABEL")],
        TagKeys.CatalogNumber => [Txxx("CATALOGNUMBER")],
        TagKeys.Track => [F("TRK", "TRCK")],
        TagKeys.TrackTotal => [Txxx("TRACKTOTAL"), Txxx("TOTALTRACKS")],
        TagKeys.Disc => [F("TPA", "TPOS")],
        TagKeys.DiscTotal => [Txxx("DISCTOTAL"), Txxx("TOTALDISCS")],
        TagKeys.Key => [F("TKE", "TKEY")],
        TagKeys.Bpm => [F("TBP", "TBPM")],
        TagKeys.Isrc => [F("TRC", "TSRC")],
        TagKeys.Upc => [Txxx("UPC"), Txxx("BARCODE")],
        TagKeys.Compilation => [F("TCP", "TCMP")],
        TagKeys.Comment => [$"{F("COM", "COMM")}:"],
        _ => [],
    };

    public override string OtherKeyOf(string name)
    {
        var colon = name.IndexOf(':');
        return (colon < 0 ? name : name[(colon + 1)..]).ToLowerInvariant();
    }

    /// <summary>The key Convert writes lyrics under, as a USLT frame. No request can name it: a tag's name has no "=".</summary>
    public const string Lyrics = "=lyrics";

    public override string NameForNew(string key)
    {
        if (key == Lyrics)
            return "USLT:";
        var id = key.ToUpperInvariant();
        return Id3Frames.IsTextFrame(id, Version) ? id : Txxx(id);
    }

    // Frame IDs are upper case; TXXX descriptions are compared without case
    public override StringComparer Comparer => StringComparer.OrdinalIgnoreCase;
    public override bool TotalsInNumber => true;
}

internal static class Id3Frames
{
    private static readonly HashSet<string> Text23 =
    [
        "TALB", "TBPM", "TCOM", "TCON", "TCOP", "TDAT", "TDLY", "TENC", "TEXT", "TFLT", "TIME", "TIT1", "TIT2", "TIT3",
        "TKEY", "TLAN", "TLEN", "TMED", "TOAL", "TOFN", "TOLY", "TOPE", "TORY", "TOWN", "TPE1", "TPE2", "TPE3", "TPE4",
        "TPOS", "TPUB", "TRCK", "TRDA", "TRSN", "TRSO", "TSIZ", "TSRC", "TSSE", "TYER", "TCMP", "TSO2", "TSOA", "TSOP",
        "TSOT", "TSOC",
    ];

    private static readonly HashSet<string> Text24Only =
        ["TDEN", "TDOR", "TDRC", "TDRL", "TDTG", "TIPL", "TMCL", "TMOO", "TPRO", "TSST"];

    public static bool IsTextFrame(string id, int version) => version switch
    {
        2 => id.Length == 3 && id[0] == 'T' && id != "TXX",
        3 => Text23.Contains(id),
        _ => (Text23.Contains(id) && id is not ("TDAT" or "TIME" or "TORY" or "TRDA" or "TSIZ" or "TYER")) || Text24Only.Contains(id),
    };
}

/// <summary>
/// MP3 with an ID3v2 tag (versions 2.2, 2.3 and 2.4, each kept as it is). A save writes the tag again: frames nobody
/// changed keep their own bytes, changed text frames are written new, new ones go at the end. The audio after the
/// tag is copied byte for byte; an ID3v1 tag at the end gets the same title, artist, album, year, comment and track.
/// Tags Coral can't change safely (unsynchronised, compressed, with an extended header or a footer) are left out.
/// </summary>
internal sealed class Mp3File : ITagFormat
{
    private sealed record Frame(string Id, byte[] Raw, byte[] Body, bool Opaque);

    private sealed record Tag(int Version, List<Frame> Frames, long End, int AreaSize, bool Present);

    public string Name => "MP3";

    private const int V1Size = 128;

    internal static int Synchsafe(ReadOnlySpan<byte> b) => (b[0] << 21) | (b[1] << 14) | (b[2] << 7) | b[3];

    internal static void WriteSynchsafe(Span<byte> b, int value)
    {
        b[0] = (byte)((value >> 21) & 0x7F);
        b[1] = (byte)((value >> 14) & 0x7F);
        b[2] = (byte)((value >> 7) & 0x7F);
        b[3] = (byte)(value & 0x7F);
    }

    private static Tag ParseTag(Stream stream)
    {
        stream.Position = 0;
        var header = new byte[10];
        if (stream.ReadAtLeast(header, 10, throwOnEndOfStream: false) < 10 || !header.AsSpan(0, 3).SequenceEqual("ID3"u8))
            return new Tag(3, [], 0, 0, false);

        var version = header[3];
        if (version is < 2 or > 4)
            throw new UnsupportedTagFormatException($"Coral doesn't write ID3v2.{version}.");
        var flags = header[5];
        // 2.2 and 2.3 unsynchronise the whole tag: read without it, and written new without it (a valid tag too).
        // 2.4 does it frame by frame, which Coral doesn't write.
        var unsynchronised = (flags & 0x80) != 0;
        if (unsynchronised && version == 4)
            throw new UnsupportedTagFormatException("The ID3 tag is unsynchronised.");
        if ((flags & 0x40) != 0)
            throw new UnsupportedTagFormatException(version == 2 ? "The ID3 tag is compressed." : "The ID3 tag has an extended header.");
        if ((flags & 0x10) != 0)
            throw new UnsupportedTagFormatException("The ID3 tag has a footer.");

        var size = Synchsafe(header.AsSpan(6));
        if (10L + size > stream.Length)
            throw new InvalidDataException("The ID3 tag is longer than the file.");
        var area = new byte[size];
        stream.ReadExactly(area);
        if (unsynchronised)
            area = Resynchronise(area);

        var frames = new List<Frame>();
        var idLength = version == 2 ? 3 : 4;
        var headerLength = version == 2 ? 6 : 10;
        var position = 0;
        // An unsynchronised area is shorter than its size says once it is read
        while (position + headerLength <= area.Length && area[position] != 0)
        {
            var id = Encoding.ASCII.GetString(area, position, idLength);
            if (!id.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9'))
                throw new InvalidDataException("An ID3 frame has a damaged name.");
            int length;
            var opaque = false;
            if (version == 2)
                length = (area[position + 3] << 16) | (area[position + 4] << 8) | area[position + 5];
            else
            {
                length = version == 4 ? Synchsafe(area.AsSpan(position + 4)) : (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(area.AsSpan(position + 4));
                var format = area[position + 9];
                // 2.4: grouping, compression, encryption, unsynchronisation, data length; 2.3: compression, encryption, grouping
                opaque = version == 4 ? (format & 0x4F) != 0 : (format & 0xE0) != 0;
            }
            if (length < 0 || position + headerLength + length > area.Length)
                throw new InvalidDataException("An ID3 frame is longer than its tag.");
            var raw = area.AsSpan(position, headerLength + length).ToArray();
            frames.Add(new Frame(id, raw, raw[headerLength..], opaque));
            position += headerLength + length;
        }
        return new Tag(version, frames, 10 + size, size, true);
    }

    /// <summary>An unsynchronised tag as written before: each 0xFF 0x00 is 0xFF.</summary>
    private static byte[] Resynchronise(byte[] area)
    {
        var result = new List<byte>(area.Length);
        for (var i = 0; i < area.Length; i++)
        {
            result.Add(area[i]);
            if (area[i] == 0xFF && i + 1 < area.Length && area[i + 1] == 0x00)
                i++;
        }
        return result.ToArray();
    }

    /// <summary>A Lyrics3 block just before the ID3v1 tag. ffmpeg reads them as audio, so their ID3v1 tag stays as it is.</summary>
    private static bool HasLyrics3(Stream stream)
    {
        if (stream.Length < V1Size + 9)
            return false;
        var marker = new byte[9];
        stream.Position = stream.Length - V1Size - 9;
        stream.ReadExactly(marker);
        return marker.AsSpan().SequenceEqual("LYRICS200"u8) || marker.AsSpan().SequenceEqual("LYRICSEND"u8);
    }

    // MARK: Text

    private static Encoding Decoder(byte encoding) => encoding switch
    {
        0 => Encoding.Latin1,
        1 => Encoding.Unicode, // with a BOM, which GetString below reads
        2 => Encoding.BigEndianUnicode,
        3 => Encoding.UTF8,
        _ => throw new InvalidDataException("An ID3 text frame has an unknown encoding."),
    };

    private static string DecodeText(byte encoding, ReadOnlySpan<byte> bytes)
    {
        if (encoding == 1 && bytes.Length >= 2)
        {
            if (bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes[2..]);
            if (bytes[0] == 0xFF && bytes[1] == 0xFE)
                bytes = bytes[2..];
        }
        return Decoder(encoding).GetString(bytes);
    }

    /// <summary>Splits text at its terminator (one zero byte, or two for UTF-16).</summary>
    private static int Terminator(byte encoding, ReadOnlySpan<byte> bytes)
    {
        if (encoding is 0 or 3)
            return bytes.IndexOf((byte)0);
        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            if (bytes[i] == 0 && bytes[i + 1] == 0)
                return i;
        }
        return -1;
    }

    /// <summary>The values of a text frame; several values (2.4) are joined by "; ", as Coral shows them.</summary>
    private static string Values(byte encoding, ReadOnlySpan<byte> bytes)
    {
        var parts = new List<string>();
        var width = encoding is 1 or 2 ? 2 : 1;
        while (bytes.Length > 0)
        {
            var end = Terminator(encoding, bytes);
            parts.Add(DecodeText(encoding, end < 0 ? bytes : bytes[..end]));
            if (end < 0)
                break;
            bytes = bytes[(end + width)..];
        }
        while (parts.Count > 1 && parts[^1].Length == 0)
            parts.RemoveAt(parts.Count - 1);
        return string.Join("; ", parts);
    }

    /// <summary>A text frame as a tag: TIT2 "Title", TXXX:MOOD "calm", COMM: "comment". Null for other frames.</summary>
    private static NativeEntry? TextEntry(Frame frame, int version)
    {
        if (frame.Opaque || frame.Body.Length < 1)
            return null;
        var body = frame.Body.AsSpan();
        var encoding = body[0];
        if (encoding > 3)
            return null;
        var width = encoding is 1 or 2 ? 2 : 1;
        var userText = version == 2 ? "TXX" : "TXXX";
        var comment = version == 2 ? "COM" : "COMM";

        if (frame.Id == userText)
        {
            var end = Terminator(encoding, body[1..]);
            if (end < 0)
                return null;
            var description = DecodeText(encoding, body.Slice(1, end));
            var value = Values(encoding, body[(1 + end + width)..]);
            return AppDataDetector.IsAppData(value) ? null : new NativeEntry($"{frame.Id}:{description}", value, frame);
        }
        if (frame.Id == comment)
        {
            if (body.Length < 4)
                return null;
            var end = Terminator(encoding, body[4..]);
            if (end < 0)
                return null;
            var description = DecodeText(encoding, body.Slice(4, end));
            // Comments with a description (iTunNORM, iTunSMPB) are other apps' data
            if (description.Length > 0)
                return null;
            return new NativeEntry($"{frame.Id}:", Values(encoding, body[(4 + end + width)..]), frame);
        }
        if (Id3Frames.IsTextFrame(frame.Id, version) || (frame.Id[0] == 'T' && version != 2 && frame.Id != "TXXX"))
            return new NativeEntry(frame.Id, Values(encoding, body[1..]), frame);
        return null;
    }

    /// <summary>
    /// The text of a USLT frame (ULT in 2.2), or null for any other. The tag editor leaves lyrics to other apps; Convert
    /// takes them along.
    /// </summary>
    public static string? LyricsOf(AppDataEntry frame)
    {
        var header = frame.Name switch { "USLT" => 10, "ULT" => 6, _ => 0 };
        // The encoding, a language of 3 letters, a description, the text
        if (header == 0 || frame.Data.Length < header + 4 || frame.Data[header] is var encoding && encoding > 3)
            return null;
        var rest = frame.Data.AsSpan(header + 4);
        var end = Terminator(encoding, rest);
        return end < 0 ? null : Values(encoding, rest[(end + (encoding is 1 or 2 ? 2 : 1))..]);
    }

    private static bool IsPicture(Frame frame, int version) => frame.Id == PictureId(version) && !frame.Opaque;

    private static string PictureId(int version) => version == 2 ? "PIC" : "APIC";

    /// <summary>A picture's frame: Latin-1 with no description, a JPEG or a PNG.</summary>
    private static Frame PictureFrame(FilePicture picture, int version)
    {
        byte[] type = version == 2
            ? picture.Mime == "image/png" ? "PNG"u8.ToArray() : "JPG"u8.ToArray()
            : [.. Encoding.Latin1.GetBytes(picture.Mime), 0];
        byte[] body = [0, .. type, (byte)picture.Type, 0, .. picture.Data];
        return new Frame(PictureId(version), FrameBytes(PictureId(version), body, version), body, false);
    }

    private static FilePicture ParsePicture(Frame frame, int version)
    {
        var body = frame.Body.AsSpan();
        var encoding = body[0];
        string mime;
        int position;
        if (version == 2)
        {
            mime = Encoding.ASCII.GetString(body.Slice(1, 3)).ToUpperInvariant() switch
            {
                "PNG" => "image/png",
                _ => "image/jpeg",
            };
            position = 4;
        }
        else
        {
            var end = body[1..].IndexOf((byte)0);
            mime = Encoding.Latin1.GetString(body.Slice(1, end));
            position = 2 + end;
        }
        var type = body[position];
        var rest = body[(position + 1)..];
        var descriptionEnd = Terminator(encoding, rest);
        var description = descriptionEnd < 0 ? "" : DecodeText(encoding, rest[..descriptionEnd]);
        var data = descriptionEnd < 0 ? [] : rest[(descriptionEnd + (encoding is 1 or 2 ? 2 : 1))..].ToArray();
        return new FilePicture(type, mime, description, data);
    }

    // MARK: Reading

    public FileTags Read(Stream stream)
    {
        var tag = ParseTag(stream);
        var entries = TextEntries(tag, stream);
        var appData = new List<AppDataEntry>();
        var pictures = new List<FilePicture>();
        foreach (var frame in tag.Frames)
        {
            if (IsPicture(frame, tag.Version))
                pictures.Add(ParsePicture(frame, tag.Version));
            else if (!entries.Any(e => ReferenceEquals(e.Raw, frame)))
                appData.Add(new AppDataEntry(frame.Id, frame.Raw));
        }
        return new FileTags(View(entries, tag.Version), appData, pictures);
    }

    private static List<NativeEntry> TextEntries(Tag tag, Stream stream)
    {
        if (!tag.Present)
            return V1Entries(stream);
        return tag.Frames.Select(f => TextEntry(f, tag.Version)).OfType<NativeEntry>().ToList();
    }

    /// <summary>
    /// The tags as the editor shows them. In 2.2 and 2.3 a full date is the year (TYER) and the day and month (TDAT,
    /// "DDMM"); the editor shows "2021-05-14".
    /// </summary>
    private static List<TagEntry> View(List<NativeEntry> entries, int version)
    {
        var naming = new Id3Naming(version);
        if (version == 4)
            return NativeTags.View(entries, naming);
        var day = version == 2 ? "TDA" : "TDAT";
        var dayEntry = entries.FirstOrDefault(e => e.Name == day);
        var view = NativeTags.View(entries.Where(e => e != dayEntry).ToList(), naming);
        var date = view.FindIndex(t => t.Key == TagKeys.Date);
        if (dayEntry != null && date >= 0 && FullDate(view[date].Value, dayEntry.Value) is { } full)
            view[date] = new TagEntry(TagKeys.Date, full);
        else if (dayEntry != null)
            view.Add(new TagEntry(naming.OtherKeyOf(day), dayEntry.Value));
        return view;
    }

    private static string? FullDate(string year, string ddmm) =>
        year.Length == 4 && year.All(char.IsAsciiDigit) && ddmm.Length == 4 && ddmm.All(char.IsAsciiDigit)
            ? $"{year}-{ddmm[2..]}-{ddmm[..2]}"
            : null;

    // MARK: Writing

    public void Write(Stream source, Stream target, TagChanges changes)
    {
        var tag = ParseTag(source);
        var version = tag.Present ? tag.Version : 3;
        var naming = new Id3Naming(version);
        var entries = TextEntries(tag, source);

        // A frame Coral can't read as text (compressed, encrypted) must not get a second frame of the same name
        var opaque = tag.Frames.Where(f => f.Opaque).Select(f => f.Id).ToHashSet();
        if (changes.Cover != null && opaque.Contains(PictureId(version)))
            throw new UnsupportedTagFormatException("The cover is compressed or encrypted.");
        foreach (var key in changes.Tags.Keys)
        {
            if (naming.NamesOf(key).Any(n => opaque.Contains(n.Split(':')[0])))
                throw new UnsupportedTagFormatException("A frame Coral would change is compressed or encrypted.");
        }

        var tags = SplitDate(changes.Tags, version, entries);
        NativeTags.Apply(entries, tags, naming);

        var oldFrames = changes.Cover is { } cover
            ? CoverPlace.Put(tag.Frames, f => IsPicture(f, version) ? ParsePicture(f, version).Type : null,
                cover.Picture is { } picture ? PictureFrame(picture, version) : null)
            : tag.Frames;

        // The frames in their old order: text frames as they are now, pictures and other frames as they were
        var frames = new List<byte[]>();
        var placed = new HashSet<NativeEntry>();
        foreach (var frame in oldFrames)
        {
            var entry = entries.FirstOrDefault(e => ReferenceEquals(e.Raw, frame));
            if (entry != null)
            {
                frames.Add(frame.Raw);
                placed.Add(entry);
                continue;
            }
            var wasText = tag.Present && TextEntry(frame, version) != null;
            if (wasText)
            {
                // Changed: written new in this place; removed: gone
                var changed = entries.FirstOrDefault(e => !placed.Contains(e) && e.Raw == null && naming.Comparer.Equals(e.Name, EntryName(frame, version)));
                if (changed != null)
                {
                    frames.Add(TextFrame(changed, version));
                    placed.Add(changed);
                }
                continue;
            }
            frames.Add(frame.Raw);
        }
        foreach (var entry in entries.Where(e => !placed.Contains(e)))
            frames.Add(TextFrame(entry, version));

        // The new tag fills the old one's room when it fits, so the audio keeps its place
        var size = frames.Sum(f => f.Length);
        var room = size <= tag.AreaSize ? tag.AreaSize : size + 1024;
        // Space a removed long tag freed is given back when it is over 1 MB: the padding stays as it was
        var oldPadding = Math.Max(0, tag.AreaSize - tag.Frames.Sum(f => f.Raw.Length));
        if (room - size > TagSpace.GiveBackOver && room - size > oldPadding)
            room = size + oldPadding;
        if (room > 0x0FFFFFFF)
            throw new InvalidDataException("The ID3 tag would be larger than 256 MB.");
        var header = new byte[10];
        "ID3"u8.CopyTo(header);
        header[3] = (byte)version;
        WriteSynchsafe(header.AsSpan(6), room);
        target.Write(header);
        foreach (var frame in frames)
            target.Write(frame);
        target.Write(new byte[room - size]);

        // The audio, and an ID3v1 tag at the end with the same values
        source.Position = tag.End;
        var v1 = HasV1(source) ? source.Length - V1Size : source.Length;
        CopyRange(source, target, tag.End, v1);
        if (v1 < source.Length)
        {
            var old = new byte[V1Size];
            source.Position = v1;
            source.ReadExactly(old);
            target.Write(HasLyrics3(source) ? old : UpdateV1(old, changes.Tags));
        }
    }

    /// <summary>The name a text frame has as a tag ("TXXX:MOOD", "COMM:", "TIT2").</summary>
    private static string EntryName(Frame frame, int version) => TextEntry(frame, version)?.Name ?? frame.Id;

    /// <summary>In 2.2 and 2.3 a full date goes into TYER and TDAT; any other date into TYER as written.</summary>
    private static IReadOnlyDictionary<string, string?> SplitDate(IReadOnlyDictionary<string, string?> changes, int version, List<NativeEntry> entries)
    {
        if (version == 4 || !changes.TryGetValue(TagKeys.Date, out var date))
            return changes;
        var day = version == 2 ? "TDA" : "TDAT";
        var result = changes.ToDictionary(c => c.Key, c => c.Value);
        var dayKey = new Id3Naming(version).OtherKeyOf(day);
        var parts = date?.Split('-');
        if (parts is [{ Length: 4 } y, { Length: 2 } m, { Length: 2 } d] && (y + m + d).All(char.IsAsciiDigit))
        {
            result[TagKeys.Date] = y;
            result[dayKey] = d + m;
        }
        else if (entries.Any(e => e.Name == day))
            result[dayKey] = null;
        return result;
    }

    private static bool NeedsUnicode(string text) => text.Any(c => c > 0xFF);

    private static byte[] TextFrame(NativeEntry entry, int version)
    {
        var colon = entry.Name.IndexOf(':');
        var id = colon < 0 ? entry.Name : entry.Name[..colon];
        var description = colon < 0 ? null : entry.Name[(colon + 1)..];
        var unicode = NeedsUnicode(entry.Value) || (description != null && NeedsUnicode(description));
        // 2.4: UTF-8; 2.2 and 2.3: Latin-1 when it holds the text, else UTF-16 with a BOM
        var encoding = version == 4 ? (byte)3 : unicode ? (byte)1 : (byte)0;
        var text = encoding switch
        {
            3 => Encoding.UTF8,
            1 => Encoding.Unicode,
            _ => Encoding.Latin1,
        };
        byte[] Encode(string s) => encoding == 1 ? [0xFF, 0xFE, .. text.GetBytes(s)] : text.GetBytes(s);
        byte[] terminator = encoding == 1 ? [0, 0] : [0];

        var body = new List<byte> { encoding };
        if (id is "COMM" or "COM" or "USLT")
        {
            body.AddRange("eng"u8.ToArray());
            body.AddRange(Encode(description ?? ""));
            body.AddRange(terminator);
        }
        else if (description != null)
        {
            body.AddRange(Encode(description));
            body.AddRange(terminator);
        }
        body.AddRange(Encode(entry.Value));
        return FrameBytes(id, body.ToArray(), version);
    }

    private static byte[] FrameBytes(string id, byte[] body, int version)
    {
        if (version == 2)
        {
            if (body.Length > 0xFFFFFF)
                throw new InvalidDataException("An ID3v2.2 frame can hold 16 MB at most.");
            return [.. Encoding.ASCII.GetBytes(id), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body];
        }
        var header = new byte[10];
        Encoding.ASCII.GetBytes(id).CopyTo(header, 0);
        if (version == 4)
            WriteSynchsafe(header.AsSpan(4), body.Length);
        else
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)body.Length);
        return [.. header, .. body];
    }

    // MARK: ID3v1

    private static bool HasV1(Stream stream)
    {
        if (stream.Length < V1Size)
            return false;
        var position = stream.Position;
        stream.Position = stream.Length - V1Size;
        var head = new byte[3];
        stream.ReadExactly(head);
        stream.Position = position;
        return head.AsSpan().SequenceEqual("TAG"u8);
    }

    private static string V1Text(byte[] tag, int start, int length) =>
        Encoding.Latin1.GetString(tag, start, length).TrimEnd('\0', ' ');

    /// <summary>A file with only an ID3v1 tag: its values, as new ID3v2.3 frames.</summary>
    private static List<NativeEntry> V1Entries(Stream stream)
    {
        if (!HasV1(stream))
            return [];
        var tag = new byte[V1Size];
        stream.Position = stream.Length - V1Size;
        stream.ReadExactly(tag);
        var naming = new Id3Naming(3);
        var entries = new List<NativeEntry>();
        void Add(string key, string value)
        {
            if (value.Length > 0)
                entries.Add(new NativeEntry(naming.NamesOf(key)[0], value));
        }
        Add(TagKeys.Title, V1Text(tag, 3, 30));
        Add(TagKeys.Artist, V1Text(tag, 33, 30));
        Add(TagKeys.Album, V1Text(tag, 63, 30));
        Add(TagKeys.Date, V1Text(tag, 93, 4));
        var hasTrack = tag[125] == 0 && tag[126] != 0;
        Add(TagKeys.Comment, V1Text(tag, 97, hasTrack ? 28 : 30));
        if (hasTrack)
            Add(TagKeys.Track, tag[126].ToString());
        return entries;
    }

    private static byte[] UpdateV1(byte[] old, IReadOnlyDictionary<string, string?> changes)
    {
        var tag = (byte[])old.Clone();
        var hasTrack = tag[125] == 0 && tag[126] != 0;
        void Put(string key, int start, int length, Func<string?, string>? shape = null)
        {
            if (!changes.TryGetValue(key, out var value))
                return;
            var text = shape != null ? shape(value) : value ?? "";
            var bytes = Encoding.Latin1.GetBytes(text);
            Array.Clear(tag, start, length);
            Array.Copy(bytes, 0, tag, start, Math.Min(bytes.Length, length));
        }
        Put(TagKeys.Title, 3, 30);
        Put(TagKeys.Artist, 33, 30);
        Put(TagKeys.Album, 63, 30);
        Put(TagKeys.Date, 93, 4, v => new string((v ?? "").Where(char.IsAsciiDigit).Take(4).ToArray()));
        Put(TagKeys.Comment, 97, hasTrack ? 28 : 30);
        if (hasTrack && changes.TryGetValue(TagKeys.Track, out var track))
            tag[126] = byte.TryParse(track?.Split('/')[0], out var n) && n > 0 ? n : (byte)0;
        return tag;
    }

    internal static void CopyRange(Stream source, Stream target, long start, long end)
    {
        source.Position = start;
        var buffer = new byte[81920];
        var left = end - start;
        while (left > 0)
        {
            var n = source.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (n == 0)
                throw new EndOfStreamException();
            target.Write(buffer, 0, n);
            left -= n;
        }
    }

    /// <summary>Where the ID3v2 tag ends, as its header says (0 without one), for any form of the tag.</summary>
    private static long RawTagEnd(Stream stream)
    {
        stream.Position = 0;
        var header = new byte[10];
        if (stream.ReadAtLeast(header, 10, throwOnEndOfStream: false) < 10 || !header.AsSpan(0, 3).SequenceEqual("ID3"u8))
            return 0;
        return 10L + Synchsafe(header.AsSpan(6)) + ((header[5] & 0x10) != 0 ? 10 : 0);
    }

    /// <summary>The ID3v2 tag's bytes as stored, then the ID3v1 tag's (if any): a 4-byte length leads the first.</summary>
    public byte[] Snapshot(Stream stream)
    {
        var end = RawTagEnd(stream);
        var v2 = new byte[end];
        stream.Position = 0;
        stream.ReadExactly(v2);
        var v1 = HasV1(stream) ? new byte[V1Size] : [];
        if (v1.Length > 0)
        {
            stream.Position = stream.Length - V1Size;
            stream.ReadExactly(v1);
        }
        var length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, v2.Length);
        return [.. length, .. v2, .. v1];
    }

    public void Restore(Stream source, Stream target, byte[] snapshot)
    {
        var v2Length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(snapshot);
        target.Write(snapshot, 4, v2Length);
        var start = RawTagEnd(source);
        var end = HasV1(source) ? source.Length - V1Size : source.Length;
        CopyRange(source, target, start, end);
        target.Write(snapshot, 4 + v2Length, snapshot.Length - 4 - v2Length);
    }

    public string AudioDigest(Stream stream) =>
        StreamCompare.Digest(stream, RawTagEnd(stream), HasV1(stream) ? stream.Length - V1Size : stream.Length);

    public bool SameAudio(Stream a, Stream b)
    {
        var x = RawTagEnd(a);
        var y = RawTagEnd(b);
        var xEnd = HasV1(a) ? a.Length - V1Size : a.Length;
        var yEnd = HasV1(b) ? b.Length - V1Size : b.Length;
        return StreamCompare.SameRange(a, x, xEnd, b, y, yEnd);
    }
}
