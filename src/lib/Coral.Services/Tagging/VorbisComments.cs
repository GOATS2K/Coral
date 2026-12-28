using System.Buffers.Binary;
using System.Text;

namespace Coral.Services.Tagging;

/// <summary>Vorbis comment names (FLAC, Ogg Vorbis, Opus). Names are compared without case, as the spec says.</summary>
internal sealed class VorbisNaming : TagNaming
{
    public static readonly VorbisNaming Instance = new();

    // Only names that mean the same tag. PUBLISHER, ORGANIZATION, DESCRIPTION and the like stay tags of their own
    private static readonly Dictionary<string, string[]> Names = new()
    {
        [TagKeys.Title] = ["TITLE"],
        [TagKeys.Artist] = ["ARTIST"],
        [TagKeys.Album] = ["ALBUM"],
        [TagKeys.AlbumArtist] = ["ALBUMARTIST", "ALBUM ARTIST", "ALBUM_ARTIST"],
        [TagKeys.Date] = ["DATE"],
        [TagKeys.Genre] = ["GENRE"],
        [TagKeys.Label] = ["LABEL"],
        [TagKeys.CatalogNumber] = ["CATALOGNUMBER"],
        [TagKeys.Track] = ["TRACKNUMBER"],
        [TagKeys.TrackTotal] = ["TRACKTOTAL", "TOTALTRACKS"],
        [TagKeys.Disc] = ["DISCNUMBER"],
        [TagKeys.DiscTotal] = ["DISCTOTAL", "TOTALDISCS"],
        [TagKeys.Key] = ["INITIALKEY"],
        [TagKeys.Bpm] = ["BPM"],
        [TagKeys.Isrc] = ["ISRC"],
        [TagKeys.Upc] = ["UPC"],
        [TagKeys.Compilation] = ["COMPILATION"],
        [TagKeys.Comment] = ["COMMENT"],
    };

    public override IReadOnlyList<string> NamesOf(string key) => Names.TryGetValue(key, out var n) ? n : [];
    public override string OtherKeyOf(string name) => name.ToLowerInvariant();
    public override string NameForNew(string key) => key.ToUpperInvariant();
    public override StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>Pictures in Ogg files (base64 FLAC picture blocks); never a text tag.</summary>
    public const string PictureName = "METADATA_BLOCK_PICTURE";
}

/// <summary>
/// A Vorbis comment block: the vendor string and the "NAME=value" lines, in their order. Lines nobody changed are
/// written back with their own bytes, so a name's case and a value's bytes stay as they were.
/// </summary>
internal sealed class VorbisComments
{
    public required byte[] Vendor { get; init; }
    public required List<NativeEntry> Entries { get; init; }

    /// <summary>Reads the block's body. Opus's OpusTags may end with binary data, returned in <paramref name="rest"/>.</summary>
    public static VorbisComments Parse(byte[] body, out byte[] rest)
    {
        var reader = new ByteReader(body);
        var vendor = reader.Bytes(reader.UInt32LittleEndian());
        var count = reader.UInt32LittleEndian();
        var entries = new List<NativeEntry>();
        for (var i = 0; i < count; i++)
        {
            var line = reader.Bytes(reader.UInt32LittleEndian());
            var equals = Array.IndexOf(line, (byte)'=');
            if (equals <= 0)
                throw new InvalidDataException("A comment has no name.");
            var name = Encoding.ASCII.GetString(line, 0, equals);
            var value = Encoding.UTF8.GetString(line, equals + 1, line.Length - equals - 1);
            entries.Add(new NativeEntry(name, value, line));
        }
        rest = reader.Rest();
        return new VorbisComments { Vendor = vendor, Entries = entries };
    }

    /// <summary>The block's body as bytes; <paramref name="rest"/> follows the lines (Vorbis's framing bit, Opus's data).</summary>
    public byte[] ToBytes(ReadOnlySpan<byte> rest)
    {
        using var stream = new MemoryStream();
        var number = new byte[4];
        void Write(ReadOnlySpan<byte> bytes)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)bytes.Length);
            stream.Write(number);
            stream.Write(bytes);
        }

        Write(Vendor);
        BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)Entries.Count);
        stream.Write(number);
        foreach (var entry in Entries)
            Write(entry.Raw as byte[] ?? Encoding.UTF8.GetBytes($"{entry.Name}={entry.Value}"));
        stream.Write(rest);
        return stream.ToArray();
    }

    /// <summary>The text tags as the editor shows them, without pictures and other apps' data.</summary>
    public List<TagEntry> View() => NativeTags.View(TextEntries().ToList(), VorbisNaming.Instance);

    /// <summary>Other apps' data: values that hold base64 data ("application/…"), and legacy cover art.</summary>
    public List<AppDataEntry> AppData() => Entries.Where(IsAppData).Select(e => new AppDataEntry(e.Name, (byte[])e.Raw!)).ToList();

    /// <summary>Another app's data as the text it is stored as ("SERATO_MARKERS_V2"); null for data of another format, and for old covers.</summary>
    public static NativeEntry? TextOf(AppDataEntry data)
    {
        var line = Encoding.UTF8.GetString(data.Data);
        return line.StartsWith(data.Name + "=", StringComparison.Ordinal) && line[(data.Name.Length + 1)..] is var value && AppDataDetector.IsAppData(value)
            ? new NativeEntry(data.Name, value) : null;
    }

    public IEnumerable<NativeEntry> TextEntries() => Entries.Where(e => !IsPicture(e) && !IsAppData(e));

    /// <summary>The pictures kept as METADATA_BLOCK_PICTURE (Ogg).</summary>
    public List<FilePicture> Pictures() => Entries.Where(IsPicture).Select(e => FlacPicture.Parse(Convert.FromBase64String(e.Value))).ToList();

    private static bool IsPicture(NativeEntry e) => VorbisNaming.Instance.Comparer.Equals(e.Name, VorbisNaming.PictureName);

    // "application/" as base64 is "YXBwbGljYXRpb24v". Serato writes its markers so; COVERART is the old way of covers
    private static bool IsAppData(NativeEntry e) =>
        e.Raw != null && (AppDataDetector.IsAppData(e.Value) || VorbisNaming.Instance.Comparer.Equals(e.Name, "COVERART"));

    /// <summary>Puts a new cover in the cover's place, or removes it (Ogg).</summary>
    public void Apply(CoverChange cover)
    {
        var entries = CoverPlace.Put(Entries, e => IsPicture(e) ? FlacPicture.Parse(Convert.FromBase64String(e.Value)).Type : null,
            cover.Picture is { } picture ? new NativeEntry(VorbisNaming.PictureName, Convert.ToBase64String(FlacPicture.ToBytes(picture))) : null);
        Entries.Clear();
        Entries.AddRange(entries);
    }

    /// <summary>Applies text changes. Other apps' data and pictures can't be changed through text.</summary>
    public void Apply(IReadOnlyDictionary<string, string?> changes)
    {
        var text = TextEntries().ToList();
        var kept = Entries.Except(text).ToList();
        NativeTags.Apply(text, changes, VorbisNaming.Instance);
        // Text lines keep their place among the others: rebuild in the old order, new lines at the end
        var order = Entries.ToList();
        Entries.Clear();
        foreach (var entry in order)
        {
            if (kept.Contains(entry) || text.Contains(entry))
                Entries.Add(entry);
        }
        Entries.AddRange(text.Where(e => !order.Contains(e)));
    }
}

/// <summary>Values other apps keep for themselves, found by what they hold.</summary>
public static class AppDataDetector
{
    /// <summary>Whether a text value is data of another app: base64 that starts with "application/" (Serato).</summary>
    public static bool IsAppData(string value) => value.TrimStart().StartsWith("YXBwbGljYXRpb24v", StringComparison.Ordinal);
}
