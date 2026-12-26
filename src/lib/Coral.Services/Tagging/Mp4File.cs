using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Coral.Services.Tagging;

/// <summary>
/// The names of tags in an M4A: the four letters of an atom ("©nam"), or "----:com.apple.iTunes:LABEL" for a freeform
/// one (a "----" atom with an app and a name).
/// </summary>
internal sealed class Mp4Naming : TagNaming
{
    public static readonly Mp4Naming Instance = new();

    public const string Freeform = "----:", ITunes = "----:com.apple.iTunes:";

    // Where a key has several names, a new tag gets the first
    private static readonly Dictionary<string, string[]> Names = new()
    {
        [TagKeys.Title] = ["©nam"],
        [TagKeys.Artist] = ["©ART"],
        [TagKeys.Album] = ["©alb"],
        [TagKeys.AlbumArtist] = ["aART"],
        [TagKeys.Date] = ["©day"],
        [TagKeys.Genre] = ["©gen", "gnre"],
        [TagKeys.Label] = [ITunes + "LABEL", "©pub"],
        [TagKeys.CatalogNumber] = [ITunes + "CATALOGNUMBER"],
        [TagKeys.Track] = ["trkn"],
        [TagKeys.TrackTotal] = [ITunes + "TRACKTOTAL", ITunes + "TOTALTRACKS"],
        [TagKeys.Disc] = ["disk"],
        [TagKeys.DiscTotal] = [ITunes + "DISCTOTAL", ITunes + "TOTALDISCS"],
        [TagKeys.Key] = [ITunes + "initialkey"],
        [TagKeys.Bpm] = ["tmpo", ITunes + "BPM"],
        [TagKeys.Isrc] = [ITunes + "ISRC", "©isr", "ISRC"],
        [TagKeys.Upc] = [ITunes + "UPC", ITunes + "BARCODE"],
        [TagKeys.Compilation] = ["cpil"],
        [TagKeys.Comment] = ["©cmt"],
    };

    // Tags Coral has no field for, by the names the other formats give them
    private static readonly Dictionary<string, string> Others = new()
    {
        ["©wrt"] = "composer", ["©grp"] = "grouping", ["©lyr"] = "lyrics", ["cprt"] = "copyright", ["©too"] = "encoder",
    };

    public override IReadOnlyList<string> NamesOf(string key) => Names.GetValueOrDefault(key) ?? [];

    // The same keys as ATL's names give, so tags changed only in Coral keep theirs
    public override string OtherKeyOf(string name) =>
        name.StartsWith(ITunes, StringComparison.OrdinalIgnoreCase) && TagKeys.Normalize(name[ITunes.Length..]) is not (TagKeys.Track or TagKeys.Disc) and var key ? key
        : Others.GetValueOrDefault(name) ?? name.ToLowerInvariant();

    public override string NameForNew(string key) =>
        Others.FirstOrDefault(o => o.Value == key).Key ?? (key.StartsWith(Freeform) && key.IndexOf(':', Freeform.Length) > 0 ? key : ITunes + key.ToUpperInvariant());

    public override StringComparer Comparer => StringComparer.OrdinalIgnoreCase;
    public override bool TotalsInNumber => true;

    /// <summary>Whether a text atom of this name can be a tag. The others (©mvn, com.serato.dj, iTunSMPB) are kept as they are.</summary>
    public bool IsTag(string name) =>
        KnownKeyOf(name) != null || Others.ContainsKey(name)
        || (name.All(c => c is >= ' ' and <= '~') && !name.StartsWith(ITunes + "iTun") && name != ITunes + "Encoding Params"
            && !name.StartsWith(Freeform + "com.serato.", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// M4A (MP4 with AAC, ALAC or another codec): atoms, each a size, a name and its bytes or more atoms. The tags are in
/// moov/udta/meta/ilst. A save makes ilst new, with every tag nobody changed as stored. Free space takes up the change
/// in size; without enough, the audio behind moov moves, and so do the offsets in stco and co64 that point to it.
/// </summary>
internal sealed class Mp4File : ITagFormat
{
    /// <param name="Body">Where its content starts, after the size and the name.</param>
    /// <param name="Children">The atoms in it; empty for one Coral doesn't look into.</param>
    private sealed record Atom(string Type, long Start, long Body, long End, List<Atom> Children)
    {
        public long Size => End - Start;
        public Atom? Child(string type) => Children.FirstOrDefault(c => c.Type == type);
    }

    /// <summary>The part of the file a save changes: moov, and the free space right behind it.</summary>
    /// <param name="Bytes">Moov's bytes. The atoms in it count from its start.</param>
    /// <param name="Start">Where moov starts in the file.</param>
    /// <param name="Free">The free space right behind moov, or null.</param>
    /// <param name="Tables">The chunk offsets of every track: stco and co64.</param>
    private sealed record Parsed(byte[] Bytes, long Start, Atom Moov, Atom? Free, List<Atom> Tables)
    {
        public long MoovEnd => Start + Bytes.Length;
        public long End => Free?.End ?? MoovEnd;
        // Of the first udta only: ATL, and so the scan, reads no other
        public Atom? Udta => Moov.Child("udta");
        public Atom? Meta => Udta?.Child("meta");
        public Atom? List => Meta?.Child("ilst");
    }

    /// <summary>One atom of ilst.</summary>
    /// <param name="Values">Its values as text; null for one Coral keeps as it is.</param>
    /// <param name="Pictures">The pictures of a covr.</param>
    private sealed record Item(string Name, byte[] Raw, List<string>? Values = null, List<FilePicture>? Pictures = null);

    private const int LargestMoov = 1 << 29, LargestFree = 1 << 24, Deepest = 16;
    private const int Binary = 0, Text = 1, Jpeg = 13, Png = 14, Integer = 21;

    private static readonly HashSet<string> Containers = ["moov", "trak", "mdia", "minf", "dinf", "stbl", "udta", "meta"];

    // What iTunes writes: the metadata is a list of tags ("mdir") by Apple ("appl")
    private static readonly byte[] Handler = Make("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

    public string Name => "M4A";

    private static UnsupportedTagFormatException Refused(string why) => new(why);

    // MARK: Atoms

    private static uint UInt32(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32BigEndian(bytes);

    private static byte[] Number(long value, int width)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes[^width..];
    }

    private static byte[] Make(string type, params byte[][] parts)
    {
        var size = 8 + parts.Sum(p => (long)p.Length);
        return size > int.MaxValue ? throw Refused("The tags are too large.") : Join([Number(size, 4), Encoding.Latin1.GetBytes(type), .. parts]);
    }

    private static byte[] Join(IReadOnlyCollection<byte[]> parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var at = 0;
        foreach (var part in parts)
        {
            part.CopyTo(result, at);
            at += part.Length;
        }
        return result;
    }

    /// <summary>The atoms from one place to another. They must fill it, or the file is refused.</summary>
    private static List<Atom> Atoms(Stream stream, long at, long end, string parent, int depth = 0)
    {
        if (depth > Deepest)
            throw Refused("The atoms are nested too deep.");
        var atoms = new List<Atom>();
        var head = new byte[16];
        while (at < end)
        {
            var length = (int)Math.Min(16, end - at);
            stream.Position = at;
            stream.ReadExactly(head, 0, length);
            // QuickTime may end a udta with a zero
            if (parent == "udta" && length == 4 && UInt32(head) == 0)
                break;
            if (length < 8)
                throw Refused($"Bytes in {parent} belong to no atom.");
            var type = Encoding.Latin1.GetString(head, 4, 4);
            long size = UInt32(head), body = at + 8;
            if (size == 1 && length == 16)
                (size, body) = (BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8)), at + 16);
            // Also a size of 0, "to the end of the file": ATL 7.22 never comes back from reading such a file
            if (size < body - at || size > end - at)
                throw Refused($"The size of {type} in {parent} is wrong.");
            atoms.Add(new Atom(type, at, body, at + size, []));
            at += size;
        }
        return atoms;
    }

    /// <summary>The atom with everything in it that Coral looks into.</summary>
    private static Atom Fill(Stream stream, Atom atom, int depth = 0)
    {
        if (!Containers.Contains(atom.Type))
            return atom;
        var from = atom.Body;
        if (atom.Type == "meta" && atom.End - from >= 8)
        {
            // Four bytes of version and flags, which some programs leave out
            var head = Bytes(stream, from, 8);
            if (Encoding.Latin1.GetString(head, 4, 4) is not ("hdlr" or "ilst" or "free" or "keys"))
                from += 4;
        }
        return atom with { Children = Atoms(stream, from, atom.End, atom.Type, depth).Select(a => Fill(stream, a, depth + 1)).ToList() };
    }

    private static byte[] Bytes(Stream stream, long start, long length)
    {
        var bytes = new byte[length];
        stream.Position = start;
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static IEnumerable<Atom> All(Atom atom) => atom.Children.SelectMany(All).Prepend(atom);

    private static Parsed Parse(Stream stream)
    {
        var top = Atoms(stream, 0, stream.Length, "file");
        if (top.Count(a => a.Type == "moov") != 1)
            throw Refused("The file has no moov atom, or several.");
        if (top.Any(a => a.Type is "moof" or "meta"))
            throw Refused("The file is fragmented, or has tags outside moov.");
        var place = top.FindIndex(a => a.Type == "moov");
        if (top[place].Size > LargestMoov)
            throw Refused("The moov atom is too large.");

        var bytes = Bytes(stream, top[place].Start, top[place].Size);
        using var memory = new MemoryStream(bytes);
        var moov = Fill(memory, Atoms(memory, 0, bytes.Length, "file")[0]);
        var free = top.ElementAtOrDefault(place + 1) is { Type: "free", Size: <= LargestFree } next && next.Body == next.Start + 8 ? next : null;
        var all = All(moov).ToList();
        var parsed = new Parsed(bytes, top[place].Start, moov, free, all.Where(a => a.Type is "stco" or "co64").ToList());

        if (all.Any(a => a.Type is "mvex" or "saio" or "iloc"))
            throw Refused("The file is fragmented, or has offsets Coral doesn't know.");
        if (all.Count(a => a.Type == "ilst") != (parsed.List == null ? 0 : 1))
            throw Refused("The file has several lists of tags, or one in an unusual place.");
        if (parsed.Meta is { } meta && !(meta.Child("hdlr") is { Size: >= 20 } handler && bytes.AsSpan((int)handler.Body + 8, 4).SequenceEqual("mdir"u8)))
            throw Refused("The tags have another form than iTunes'.");
        // ATL reads no tags there
        if (parsed.Meta is { } old && old.Children[0].Start == old.Body)
            throw Refused("The tags have no version.");
        foreach (var entries in all.Where(a => a.Type is "stsd" or "dref"))
        {
            foreach (var entry in Atoms(memory, entries.Body + 8, entries.End, entries.Type))
            {
                if (entry.Type is "drms" or "drmi" or "enca")
                    throw Refused("The audio is protected.");
                if (entries.Type == "dref" && (entry.Size < 12 || (bytes[entry.Body + 3] & 1) == 0))
                    throw Refused("The audio is in another file.");
            }
        }
        var audio = top.Where(a => a.Type == "mdat").ToList();
        if (Offsets(parsed).Any(o => !audio.Any(a => a.Body <= o.Value && o.Value <= a.End)))
            throw Refused("A chunk offset points outside the audio.");
        return parsed;
    }

    /// <param name="At">Where it is in moov.</param>
    private readonly record struct Offset(int At, int Width, long Value);

    /// <summary>Every chunk offset of a file: where a run of samples starts, counted from the start of the file.</summary>
    private static IEnumerable<Offset> Offsets(Parsed parsed) => parsed.Tables.SelectMany(t => Offsets(parsed.Bytes, t));

    private static IEnumerable<Offset> Offsets(byte[] moov, Atom table)
    {
        var width = table.Type == "co64" ? 8 : 4;
        var count = table.End - table.Body < 8 ? -1L : UInt32(moov.AsSpan((int)table.Body + 4));
        if (table.Body + 8 + count * width != table.End)
            throw Refused($"The size of {table.Type} doesn't fit its count.");
        for (var at = (int)table.Body + 8; at < table.End; at += width)
            yield return new Offset(at, width, width == 4 ? UInt32(moov.AsSpan(at)) : BinaryPrimitives.ReadInt64BigEndian(moov.AsSpan(at)));
    }

    // MARK: Tags

    private static List<Item> Items(Parsed parsed)
    {
        if (parsed.List is not { } list)
            return [];
        using var memory = new MemoryStream(parsed.Bytes);
        return Atoms(memory, list.Body, list.End, "ilst").Select(a => ItemOf(a.Type, parsed.Bytes[(int)a.Start..(int)a.End], (int)(a.Body - a.Start))).ToList();
    }

    private static Item ItemOf(string name, byte[] raw, int body)
    {
        List<Atom> parts;
        try
        {
            using var memory = new MemoryStream(raw);
            parts = Atoms(memory, body, raw.Length, name);
        }
        catch (UnsupportedTagFormatException)
        {
            return new Item(name, raw);
        }
        // Each: a type (4 bytes), a language (4), the value
        var data = parts.Where(p => p.Type == "data").ToList();
        if (data.Count == 0 || data.Any(d => d.Size < 16))
            return new Item(name, raw);
        if (name == "covr")
            return new Item(name, raw, Pictures: data.Where(d => d.Size > 16).Select(d => PictureOf(raw[((int)d.Body + 8)..(int)d.End])).ToList());

        if (name == "----" && parts is [{ Type: "mean", Size: >= 12 } mean, { Type: "name", Size: >= 12 } own, ..])
        {
            name = $"----:{TextOf(mean, 4)}:{TextOf(own, 4)}";
            parts = parts[2..];
        }
        var values = data.Select(d => ValueOf(name, (int)UInt32(raw.AsSpan((int)d.Body)), raw.AsSpan((int)d.Body + 8, (int)d.Size - 16))).ToList();
        var isTag = parts.Count == data.Count && Mp4Naming.Instance.IsTag(name) && values.All(v => v != null && !AppDataDetector.IsAppData(v) && !v.Contains('\0'));
        return new Item(name, raw, isTag ? values.OfType<string>().ToList() : null);

        string TextOf(Atom part, int skip) => Encoding.UTF8.GetString(raw.AsSpan((int)part.Body + skip, (int)part.Size - 8 - skip));
    }

    /// <summary>A value as text, empty for none; null for one Coral doesn't read.</summary>
    private static string? ValueOf(string name, int type, ReadOnlySpan<byte> data)
    {
        switch (name)
        {
            case "trkn" or "disk":
                if (type != Binary || data.Length < 6)
                    return null;
                var (number, total) = (BinaryPrimitives.ReadUInt16BigEndian(data[2..]), BinaryPrimitives.ReadUInt16BigEndian(data[4..]));
                return number == 0 && total == 0 ? "" : $"{(number == 0 ? "" : number)}/{(total == 0 ? "" : total)}";
            case "gnre":
                return type != Binary || data.Length != 2 ? null
                    : ATL.AudioData.IO.ID3v1.MusicGenre.ElementAtOrDefault(BinaryPrimitives.ReadUInt16BigEndian(data) - 1);
            case "tmpo" or "cpil":
                if (type is not (Binary or Integer) || data.Length is 0 or > 4)
                    return null;
                var value = 0u;
                foreach (var part in data)
                    value = value << 8 | part;
                return name == "tmpo" && value == 0 ? "" : value.ToString(CultureInfo.InvariantCulture);
            default:
                return type == Text ? Encoding.UTF8.GetString(data) : null;
        }
    }

    /// <summary>A picture has no type of its own here: every one is the cover.</summary>
    private static FilePicture PictureOf(byte[] data) =>
        new(3, data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png" : "image/jpeg", "", data);

    private static byte[] Data(int type, byte[] value) => Make("data", Number(type, 4), new byte[4], value);

    private static byte[] MakeItem(string name, IEnumerable<string> values)
    {
        if (name.StartsWith(Mp4Naming.Freeform))
        {
            var colon = name.IndexOf(':', Mp4Naming.Freeform.Length);
            return Make("----", [Make("mean", new byte[4], Encoding.UTF8.GetBytes(name[Mp4Naming.Freeform.Length..colon])),
                Make("name", new byte[4], Encoding.UTF8.GetBytes(name[(colon + 1)..])), .. values.Select(v => Data(Text, Encoding.UTF8.GetBytes(v)))]);
        }
        return Make(name, values.Select(v => name switch
        {
            "trkn" or "disk" => Data(Binary, [0, 0, .. Part(v, 0), .. Part(v, 1), .. new byte[name == "trkn" ? 2 : 0]]),
            "tmpo" => Data(Integer, Part(v, 0)),
            "cpil" => Data(Integer, Part(v, 0)[1..]),
            _ => Data(Text, Encoding.UTF8.GetBytes(v)),
        }).ToArray());

        // "3/12": the number, the total. StoredAs let only numbers through
        static byte[] Part(string value, int index) =>
            Number(value.Split('/').ElementAtOrDefault(index) is { Length: > 0 } text ? ushort.Parse(text, CultureInfo.InvariantCulture) : 0, 2);
    }

    /// <summary>The numbers of trkn, disk, tmpo and cpil: "01" and "1.0" are 1. No number, or no track, is 0.</summary>
    public string? StoredAs(string key, string value)
    {
        var (name, most) = key switch
        {
            TagKeys.Track => ("track number", ushort.MaxValue),
            TagKeys.TrackTotal => ("total tracks", ushort.MaxValue),
            TagKeys.Disc => ("disc number", ushort.MaxValue),
            TagKeys.DiscTotal => ("total discs", ushort.MaxValue),
            TagKeys.Bpm => ("BPM", ushort.MaxValue),
            TagKeys.Compilation => ("compilation", byte.MaxValue),
            _ => ("", 0),
        };
        if (most == 0)
            return value;
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var number)
            || number != decimal.Truncate(number))
            throw new TagValueException($"M4A files can only hold a whole number as {name}.");
        if (number > most)
            throw new TagValueException($"M4A files can only hold a number up to {most} as {name}.");
        return number == 0 && key != TagKeys.Compilation ? null : ((int)number).ToString(CultureInfo.InvariantCulture);
    }

    public FileTags Read(Stream stream)
    {
        var items = Items(Parse(stream));
        var entries = items.SelectMany(i => (i.Values ?? []).Where(v => v.Length > 0).Select(v => new NativeEntry(i.Name, v))).ToList();
        return new FileTags(NativeTags.View(entries, Mp4Naming.Instance),
            items.Where(i => i is { Values: null, Pictures: null }).Select(i => new AppDataEntry(i.Name, i.Raw)).ToList(),
            items.SelectMany(i => i.Pictures ?? []).ToList());
    }

    /// <summary>Ilst's content with the changes: an atom whose values all stay is copied as stored.</summary>
    private static byte[] NewList(List<Item> items, TagChanges changes)
    {
        var naming = Mp4Naming.Instance;
        if (items.FirstOrDefault(i => i is { Values: null, Pictures: null } && changes.Tags.ContainsKey(naming.KeyOf(i.Name))) is { } kept)
            throw Refused($"Coral can't read {kept.Name}, so it can't change it.");
        if (changes.Cover != null && items.Any(i => i is { Name: "covr", Pictures: null }))
            throw Refused("Coral can't read the cover, so it can't change it.");

        var own = items.ToDictionary(i => i, i => (i.Values ?? []).Select(v => new NativeEntry(i.Name, v, i)).ToList());
        var entries = own.Values.SelectMany(e => e).ToList();
        NativeTags.Apply(entries, changes.Tags, naming);
        var left = entries.ToHashSet();
        var hasGenre = entries.Any(e => e.Name == "©gen");

        var result = new List<byte[]>();
        foreach (var item in items)
        {
            if (item.Pictures != null)
            {
                if (changes.Cover == null)
                    result.Add(item.Raw);
                else if (item == items.First(i => i.Pictures != null))
                    AddCover();
                continue;
            }
            var stay = own[item].Where(left.Contains).ToList();
            if (stay.Count == own[item].Count && stay.All(e => e.Raw != null))
                result.Add(item.Raw);
            // A genre code gives way to the genre's name
            else if (stay.Count > 0 && !(item.Name == "gnre" && hasGenre))
                result.Add(MakeItem(item.Name == "gnre" ? "©gen" : item.Name, stay.Select(e => e.Value)));
        }
        result.AddRange(entries.Except(own.Values.SelectMany(e => e)).Select(e => MakeItem(e.Name, [e.Value])));
        if (items.All(i => i.Pictures == null))
            AddCover();
        return Join(result);

        void AddCover()
        {
            if (changes.Cover?.Picture is { } picture)
                result.Add(Make("covr", Data(picture.Mime == "image/png" ? Png : Jpeg, picture.Data)));
        }
    }

    // MARK: Writing

    public void Write(Stream source, Stream target, TagChanges changes)
    {
        var parsed = Parse(source);
        var list = Make("ilst", NewList(Items(parsed), changes));

        // What goes where: a new ilst in place of the old, or with the atoms around it that the file lacks
        var (start, end, holders) = parsed switch
        {
            { List: { } old } => (old.Start, old.End, new[] { parsed.Moov, parsed.Udta!, parsed.Meta! }),
            { Meta: { } meta } => (meta.End, meta.End, [parsed.Moov, parsed.Udta!, meta]),
            { Udta: { } udta } => (udta.Body, udta.Body, [parsed.Moov, udta]),
            _ => (parsed.Moov.End, parsed.Moov.End, [parsed.Moov]),
        };
        if (parsed.Meta == null)
            list = Make("meta", new byte[4], Handler, list);
        if (parsed.Udta == null)
            list = Make("udta", list);

        var change = list.Length - (end - start);
        if (FreeInMeta(parsed) is { } room && Resized(room, change) is { } size)
        {
            // Nothing behind the free space moves
            var free = FreeOf(parsed.Bytes.AsSpan((int)room.Body..(int)room.End), size);
            Copy(Join([parsed.Bytes[..(int)start], list, free, parsed.Bytes[(int)room.End..]]), null);
            return;
        }

        var moov = Join([parsed.Bytes[..(int)start], list, parsed.Bytes[(int)end..]]);
        foreach (var holder in holders)
        {
            // A size of 8 bytes stands behind the name
            var wide = holder.Body - holder.Start == 16;
            Put(moov, wide ? holder.Start + 8 : holder.Start, wide ? 8 : 4, holder.Size + change);
        }

        if (parsed.Free is { } behind && Resized(behind, change) is { } left)
        {
            Copy(moov, FreeOf(Bytes(source, behind.Body, behind.End - behind.Body), left));
            return;
        }
        foreach (var offset in Offsets(parsed).Where(o => o.Value >= parsed.MoovEnd))
            Put(moov, offset.At < start ? offset.At : offset.At + change, offset.Width, offset.Value + change);
        Copy(moov, null);

        void Copy(byte[] newMoov, byte[]? free)
        {
            Mp3File.CopyRange(source, target, 0, parsed.Start);
            target.Write(newMoov);
            target.Write(free);
            Mp3File.CopyRange(source, target, free == null ? parsed.MoovEnd : parsed.End, source.Length);
        }
    }

    private static void Put(byte[] bytes, long at, int width, long value)
    {
        if (width == 4 && value > uint.MaxValue)
            throw Refused("A size or an offset would be over 4 GB.");
        Number(value, width).CopyTo(bytes, at);
    }

    /// <summary>The free space right behind ilst, or null.</summary>
    private static Atom? FreeInMeta(Parsed parsed) =>
        parsed.List is { } list && parsed.Meta!.Children is var all && all.ElementAtOrDefault(all.IndexOf(list) + 1) is { Type: "free" } free
            && free.Body == free.Start + 8 ? free : null;

    /// <summary>The size of free space that takes up the change, or null when it can't: too small, or it would keep too much empty.</summary>
    private static long? Resized(Atom free, long change) =>
        free.Size - change is var size && size >= 8 && (change >= 0 || size <= TagSpace.GiveBackOver) ? size : null;

    private static byte[] FreeOf(ReadOnlySpan<byte> old, long size)
    {
        var body = new byte[size - 8];
        old[..Math.Min(old.Length, body.Length)].CopyTo(body);
        return Make("free", body);
    }

    // MARK: Undo

    /// <summary>Moov and the free space behind it, as stored: its offsets are right again when the audio is back in its old place.</summary>
    public byte[] Snapshot(Stream stream)
    {
        var parsed = Parse(stream);
        return Bytes(stream, parsed.Start, parsed.End - parsed.Start);
    }

    public void Restore(Stream source, Stream target, byte[] snapshot)
    {
        var parsed = Parse(source);
        Mp3File.CopyRange(source, target, 0, parsed.Start);
        target.Write(snapshot);
        Mp3File.CopyRange(source, target, parsed.End, source.Length);
    }

    // MARK: The audio

    /// <summary>
    /// Everything but the tags: the file before and behind <see cref="Snapshot"/>'s part, and in moov every atom except
    /// ilst, its free space and what holds them (udta, meta and its handler), which a file without tags gets from Coral.
    /// A chunk offset counts from the start of the file, or from the end of that part when the audio is behind it. So it
    /// is the same after a save only when every offset still points to the same byte.
    /// </summary>
    public string AudioDigest(Stream stream)
    {
        var parsed = Parse(stream);
        using var moov = new MemoryStream();
        Add(parsed.Moov);
        moov.Position = 0;
        string[] digests =
        [
            StreamCompare.Digest(stream, 0, parsed.Start), StreamCompare.Digest(moov, 0, moov.Length), StreamCompare.Digest(stream, parsed.End, stream.Length),
        ];
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(string.Concat(digests))));

        void Add(Atom atom)
        {
            if (atom == parsed.Moov || atom == parsed.Udta || atom == parsed.Meta)
            {
                atom.Children.ForEach(Add);
                return;
            }
            var bytes = parsed.Bytes.AsSpan((int)atom.Start, (int)atom.Size);
            if (atom == parsed.List || atom == FreeInMeta(parsed) || (atom == parsed.Meta?.Child("hdlr") && bytes.SequenceEqual(Handler)))
                return;
            if (atom.Children.Count > 0)
            {
                moov.Write(bytes[..(int)(atom.Children[0].Start - atom.Start)]);
                atom.Children.ForEach(Add);
                return;
            }
            var copy = bytes.ToArray();
            if (parsed.Tables.Contains(atom))
            {
                foreach (var offset in Offsets(parsed.Bytes, atom))
                {
                    var behind = offset.Value >= parsed.MoovEnd;
                    moov.WriteByte(behind ? (byte)1 : (byte)0);
                    moov.Write(Number(behind ? offset.Value - parsed.End : offset.Value, 8));
                }
                copy = copy[..(int)(atom.Body + 8 - atom.Start)];
            }
            moov.Write(copy);
        }
    }

    public bool SameAudio(Stream a, Stream b) => AudioDigest(a) == AudioDigest(b);
}
