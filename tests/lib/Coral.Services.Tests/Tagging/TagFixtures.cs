using System.Buffers.Binary;
using System.Text;
using CliWrap;
using Xunit;

namespace Coral.Services.Tests.Tagging;

/// <summary>
/// Made-up music files for the tag writer: two seconds of a tone in each format Coral writes, with tags, other apps'
/// data and a cover. MP3 tags are built frame by frame, so the tests hold frames no encoder writes (PRIV, GEOB).
/// </summary>
internal static class TagFixtures
{
    /// <summary>Serato-like data: base64 of "application/octet-stream", then binary.</summary>
    public const string SeratoValue = "YXBwbGljYXRpb24vb2N0ZXQtc3RyZWFtAABTZXJhdG8gTWFya2VyczIAAQFBUUZEVDB4UFVn";

    /// <summary>A small PNG of one colour, as a cover.</summary>
    public static async Task<byte[]> Picture(string directory, string colour, string size = "8x8")
    {
        var path = Path.Combine(directory, $"{colour}-{Guid.NewGuid():N}.png");
        await Ffmpeg(["-f", "lavfi", "-i", $"color={colour}:s={size}", "-frames:v", "1", path]);
        var bytes = await File.ReadAllBytesAsync(path);
        File.Delete(path);
        return bytes;
    }

    private static async Task Ffmpeg(params string[] args) =>
        await Cli.Wrap("ffmpeg").WithArguments(["-hide_banner", "-loglevel", "error", "-nostdin", .. args, "-y"]).ExecuteAsync();

    private static readonly string[] Tone = ["-f", "lavfi", "-i", "sine=frequency=440:duration=2"];

    private static string[] Metadata(Dictionary<string, string> tags) => tags.SelectMany(t => new[] { "-metadata", $"{t.Key}={t.Value}" }).ToArray();

    /// <summary>Vorbis comment tags every Vorbis-comment fixture has.</summary>
    public static Dictionary<string, string> VorbisTags() => new()
    {
        ["TITLE"] = "Moon Song",
        ["ARTIST"] = "Moon Band feat. Star",
        ["ALBUM"] = "Orbits",
        ["ALBUMARTIST"] = "Moon Band",
        ["DATE"] = "2021-05",
        ["GENRE"] = "Ambient",
        ["TRACKNUMBER"] = "3/12",
        ["DISCNUMBER"] = "1",
        ["LABEL"] = "Tide Records",
        ["mood"] = "calm",
        ["SERATO_MARKERS_V2"] = SeratoValue,
    };

    public static async Task<string> Flac(string directory, string name = "a.flac")
    {
        var path = Path.Combine(directory, name);
        var cover = Path.Combine(directory, $"{name}.png");
        await File.WriteAllBytesAsync(cover, await Picture(directory, "red"));
        await Ffmpeg([.. Tone, "-i", cover, "-map", "0:a", "-map", "1", "-c:a", "flac", "-c:v", "copy", "-disposition:v", "attached_pic",
            .. Metadata(VorbisTags()), path]);
        File.Delete(cover);
        return path;
    }

    /// <summary>ffmpeg's own Vorbis encoder (experimental, stereo only): Homebrew's ffmpeg has no libvorbis.</summary>
    public static readonly string[] Vorbis = ["-c:a", "vorbis", "-strict", "-2", "-ac", "2"];

    public static async Task<string> Ogg(string directory, string codec, string name)
    {
        var path = Path.Combine(directory, name);
        var picture = Convert.ToBase64String(FlacPictureBlock(await Picture(directory, "red")));
        var tags = VorbisTags();
        tags["METADATA_BLOCK_PICTURE"] = picture;
        string[] encoder = codec == "opus" ? ["-c:a", "libopus", "-b:a", "48k"] : Vorbis;
        await Ffmpeg([.. Tone, .. encoder, .. Metadata(tags), path]);
        return path;
    }

    public static async Task<string> Wav(string directory)
    {
        var path = Path.Combine(directory, "a.wav");
        await Ffmpeg([.. Tone, path]);
        return path;
    }

    /// <summary>A WMA: a type Coral reads but doesn't write.</summary>
    public static async Task<string> Wma(string directory)
    {
        var path = Path.Combine(directory, "a.wma");
        await Ffmpeg([.. Tone, "-c:a", "wmav2", path]);
        return path;
    }

    /// <summary>One atom of an MP4.</summary>
    public static byte[] Atom(string type, params byte[][] parts)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, 8 + parts.Sum(p => p.Length));
        return [.. size, .. Encoding.Latin1.GetBytes(type), .. parts.SelectMany(p => p)];
    }

    /// <summary>A value of a tag: 1 is text, 21 a number, 0 binary.</summary>
    public static byte[] AtomData(int type, byte[] value) => Atom("data", [0, 0, 0, (byte)type, 0, 0, 0, 0], value);
    public static byte[] AtomText(string name, params string[] values) => Atom(name, values.Select(v => AtomData(1, Encoding.UTF8.GetBytes(v))).ToArray());

    public static byte[] Freeform(string app, string name, string value) =>
        Atom("----", Atom("mean", new byte[4], Encoding.UTF8.GetBytes(app)), Atom("name", new byte[4], Encoding.UTF8.GetBytes(name)), AtomData(1, Encoding.UTF8.GetBytes(value)));

    /// <summary>What iTunes writes for gapless playback.</summary>
    public const string Smpb = " 00000000 00000840 00000351 0000000000E27C6F 00000000 00000000 00000000 00000000 00000000 00000000 00000000 00000000";

    /// <summary>The tags of an M4A, in the order iTunes and Serato write them, with data no save may change.</summary>
    public static async Task<byte[][]> Mp4Tags(string directory) =>
    [
        AtomText("©nam", "Moon Song"), AtomText("©ART", "Moon Band feat. Star"), AtomText("©alb", "Orbits"), AtomText("aART", "Moon Band"),
        AtomText("©day", "2021-05"), AtomText("©gen", "Ambient"),
        Atom("trkn", AtomData(0, [0, 0, 0, 3, 0, 12, 0, 0])), Atom("disk", AtomData(0, [0, 0, 0, 1, 0, 0])),
        Freeform("com.apple.iTunes", "iTunSMPB", Smpb), Freeform("com.serato.dj", "markersv2", SeratoValue),
        Freeform("com.apple.iTunes", "LABEL", "Tide Records"), Freeform("com.example", "Mood", "calm"),
        Atom("pgap", AtomData(21, [0])), Atom("covr", AtomData(14, await Picture(directory, "red"))),
        Atom("xyz1", AtomData(0, [1, 0, 2, 0, 3])), AtomText("©too", "Some Encoder 1.0"),
    ];

    /// <summary>How an M4A of the tests is laid out.</summary>
    /// <param name="Audio">Where the audio is: "last", "first", or "both" sides of moov (its second half behind it).</param>
    /// <param name="FreeInMeta">Free space behind ilst: its whole size, 0 for none. FreeBehind: the same right behind moov.</param>
    public record Mp4Layout(string Audio = "last", int FreeInMeta = 0, int FreeBehind = 0, bool Wide = false, bool Tagged = true, string Codec = "aac",
        bool Chapters = false);

    /// <summary>An M4A of ffmpeg's audio in the layout, with a "chpl", a "uuid" and an unknown atom next to the tags.</summary>
    public static async Task<string> Mp4(string directory, Mp4Layout layout, byte[][]? tags = null, string name = "a.m4a")
    {
        var path = Path.Combine(directory, name);
        var chapters = Path.Combine(directory, "chapters.txt");
        await File.WriteAllTextAsync(chapters, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1\nSTART=0\nEND=1\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1\nSTART=1\nEND=2\ntitle=Two\n");
        await Ffmpeg([.. Tone, .. layout.Chapters ? new[] { "-i", chapters } : [], "-map", "0:a", "-c:a", layout.Codec, "-map_metadata", "-1",
            .. layout.Chapters ? new[] { "-map_chapters", "1" } : [], "-fflags", "+bitexact", "-f", "ipod", path]);
        File.Delete(chapters);
        var file = await File.ReadAllBytesAsync(path);
        var top = Atoms(file, 0, file.Length);
        var audio = Assert.Single(top, a => a.Type == "mdat");
        var tracks = Atoms(file, top.Single(a => a.Type == "moov").Start + 8, top.Single(a => a.Type == "moov").End)
            .Where(a => a.Type != "udta").Select(a => InChunks(file[a.Start..a.End])).ToArray();

        byte[][] list = [Atom("ilst", tags ?? await Mp4Tags(directory)), .. layout.FreeInMeta > 0 ? new[] { Atom("free", Enumerable.Repeat((byte)1, layout.FreeInMeta - 8).ToArray()) } : []];
        byte[] handler = Atom("hdlr", [0, 0, 0, 0, 0, 0, 0, 0, .. "mdirappl"u8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        byte[] udta = layout.Tagged ? Atom("udta", Atom("chpl", [1, 0, 0, 0, 0, 0, 0, 0, 0]), Atom("meta", [new byte[4], handler, .. list]), Atom("Xtra", [9, 9])) : [];
        // The tags stand before the tracks, so the offsets themselves move too
        var moov = Atom("moov", [tracks[0], udta, .. tracks[1..]]);
        if (layout.Wide)
            moov = Atom("moov", [tracks[0], udta, .. tracks[1..].Select(Widened)]);
        byte[] free = layout.FreeBehind > 0 ? Atom("free", new byte[layout.FreeBehind - 8]) : [];

        // Split where a chunk of the audio starts, so each side is whole
        var starts = ChunkOffsets(Atom("moov", tracks)).Order().ToList();
        var split = layout.Audio switch { "last" => audio.Start + 8, "first" => audio.End, _ => (int)starts[starts.Count / 2] };
        byte[] head = file[..top[0].End], before = split > audio.Start + 8 ? Atom("mdat", file[(audio.Start + 8)..split]) : [];
        byte[] behind = split < audio.End ? Atom("mdat", file[split..audio.End]) : [];
        byte[] tail = [.. Atom("uuid", Enumerable.Range(0, 30).Select(i => (byte)i).ToArray())];
        var moovAt = head.Length + before.Length;
        Offsets(moov, (offset, _) => offset < split
            ? offset - audio.Start + head.Length
            : offset - split + moovAt + moov.Length + free.Length + 8);
        await File.WriteAllBytesAsync(path, [.. head, .. before, .. moov, .. free, .. behind, .. tail]);
        return path;
    }

    /// <summary>ffmpeg writes the audio as one chunk: the same samples in chunks of 3, so there are many offsets.</summary>
    private static byte[] InChunks(byte[] atom)
    {
        var type = Encoding.Latin1.GetString(atom, 4, 4);
        var parts = Atoms(atom, 8, atom.Length).ToList();
        if (type is "trak" or "mdia" or "minf")
            return Atom(type, parts.Select(a => InChunks(atom[a.Start..a.End])).ToArray());
        if (type != "stbl")
            return atom;
        uint At(string name, int at) => BinaryPrimitives.ReadUInt32BigEndian(atom.AsSpan(parts.Single(a => a.Type == name).Start + 8 + at));
        var samples = (int)At("stsz", 8);
        if (At("stco", 4) != 1 || At("stsz", 4) != 0 || samples < 20)
            return atom;
        var chunks = Enumerable.Range(0, samples).Chunk(3).ToList();
        var offsets = chunks.Select(c => At("stco", 8) + (uint)Enumerable.Range(0, c[0]).Sum(i => At("stsz", 12 + i * 4))).ToList();
        byte[] Numbers(params IEnumerable<uint> values) => values.SelectMany(v => BitConverter.GetBytes(v).Reverse()).ToArray();
        return Atom("stbl", parts.Select(a => a.Type switch
        {
            // The last chunk may hold fewer
            "stsc" => Atom("stsc", Numbers(0, 2, 1, 3, 1, (uint)chunks.Count, (uint)chunks[^1].Length, 1)),
            "stco" => Atom("stco", Numbers([0, (uint)offsets.Count, .. offsets])),
            _ => atom[a.Start..a.End],
        }).ToArray());
    }

    public record AtomPlace(string Type, int Start, int End);

    /// <summary>The atoms of a range; its sizes are trusted.</summary>
    public static List<AtomPlace> Atoms(byte[] file, int start, int end)
    {
        var atoms = new List<AtomPlace>();
        for (var at = start; at + 8 <= end;)
        {
            // 0: to the end of the file; 1: the size is in the next 8 bytes
            var size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at)) switch
            {
                0 => end - at,
                1 => (int)BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(at + 8)),
                var s => s,
            };
            atoms.Add(new AtomPlace(Encoding.Latin1.GetString(file, at + 4, 4), at, at + size));
            at += size;
        }
        return atoms;
    }

    /// <summary>The first atom at the end of a path of names ("moov/udta/meta/ilst").</summary>
    public static AtomPlace AtomAt(byte[] file, string path)
    {
        var found = new AtomPlace("", -8, file.Length);
        foreach (var name in path.Split('/'))
            found = Atoms(file, found.Start + (found.Type == "meta" ? 12 : 8), found.End).First(a => a.Type == name);
        return found;
    }

    /// <summary>Every chunk offset, in the order of the tracks, found without Coral's code.</summary>
    public static List<long> ChunkOffsets(byte[] file)
    {
        var result = new List<long>();
        Offsets(file, (offset, _) =>
        {
            result.Add(offset);
            return offset;
        });
        return result;
    }

    /// <summary>Changes every chunk offset in place.</summary>
    /// <param name="change">Gets an offset and its number.</param>
    public static void Offsets(byte[] file, Func<long, int, long> change)
    {
        var count = 0;
        Walk(0, file.Length);

        void Walk(int start, int end)
        {
            foreach (var atom in Atoms(file, start, end))
            {
                if (atom.Type is "moov" or "trak" or "mdia" or "minf" or "stbl")
                    Walk(atom.Start + 8, atom.End);
                for (var at = atom.Start + 16; atom.Type == "stco" && at < atom.End; at += 4)
                    BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), (uint)change(BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at)), count++));
                for (var at = atom.Start + 16; atom.Type == "co64" && at < atom.End; at += 8)
                    BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(at), change(BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(at)), count++));
            }
        }
    }

    /// <summary>The atom with its stco as a co64.</summary>
    private static byte[] Widened(byte[] atom)
    {
        var type = Encoding.Latin1.GetString(atom, 4, 4);
        if (type == "stco")
            return Atom("co64", atom[8..16], Enumerable.Range(0, (atom.Length - 16) / 4).SelectMany(i => new byte[4].Concat(atom[(16 + i * 4)..(20 + i * 4)])).ToArray());
        return type is "trak" or "mdia" or "minf" or "stbl" ? Atom(type, Atoms(atom, 8, atom.Length).Select(a => Widened(atom[a.Start..a.End])).ToArray()) : atom;
    }

    /// <summary>One chunk of a WAV or AIFF. Pad: whether an odd one gets its pad byte.</summary>
    public record Chunk(string Id, byte[] Data, bool Pad = true);

    /// <summary>The chunks of a whole WAV or AIFF.</summary>
    public static List<Chunk> ChunksOf(byte[] file)
    {
        var aiff = file[0] == 'F';
        var chunks = new List<Chunk>();
        for (var at = 12; at + 8 <= file.Length && file[at] != 0;)
        {
            var size = (int)(aiff ? BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 4)) : BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at + 4)));
            chunks.Add(new Chunk(Encoding.ASCII.GetString(file, at, 4), file.AsSpan(at + 8, size).ToArray()));
            at += 8 + size + (size & 1);
        }
        return chunks;
    }

    /// <summary>The chunks as bytes, or the entries of INFO.</summary>
    public static byte[] ChunkBytes(bool aiff, params Chunk[] chunks)
    {
        var result = new List<byte>();
        foreach (var chunk in chunks)
        {
            var size = new byte[4];
            if (aiff)
                BinaryPrimitives.WriteInt32BigEndian(size, chunk.Data.Length);
            else
                BinaryPrimitives.WriteInt32LittleEndian(size, chunk.Data.Length);
            result.AddRange([.. Encoding.ASCII.GetBytes(chunk.Id), .. size, .. chunk.Data, .. new byte[chunk.Pad ? chunk.Data.Length & 1 : 0]]);
        }
        return result.ToArray();
    }

    /// <summary>A WAV or AIFF of these chunks.</summary>
    /// <param name="wrongBy">How much more than its real size the header says.</param>
    public static byte[] ChunkFile(bool aiff, IEnumerable<Chunk> chunks, int wrongBy = 0, string? type = null)
    {
        var body = ChunkBytes(aiff, chunks.ToArray());
        var file = ChunkBytes(aiff, new Chunk(aiff ? "FORM" : "RIFF", [.. Encoding.ASCII.GetBytes(type ?? (aiff ? "AIFF" : "WAVE")), .. body], Pad: false));
        if (aiff)
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(4), file.Length - 8 + wrongBy);
        else
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), file.Length - 8 + wrongBy);
        return file;
    }

    public static Chunk Info(params (string Id, string Value)[] entries) =>
        new("LIST", [.. "INFO"u8, .. ChunkBytes(false, entries.Select(e => new Chunk(e.Id, [.. Encoding.UTF8.GetBytes(e.Value), 0])).ToArray())]);

    /// <summary>The format and the audio of a tone: "fmt " and "data", or COMM and SSND.</summary>
    public static async Task<Chunk[]> Audio(string directory, bool aiff, int bits = 16, string? codec = null)
    {
        var path = Path.Combine(directory, $"tone-{Guid.NewGuid():N}{(codec != null ? ".aifc" : aiff ? ".aiff" : ".wav")}");
        await Ffmpeg([.. Tone, "-c:a", codec ?? $"pcm_s{bits}{(aiff ? "be" : "le")}", .. aiff ? new[] { "-f", "aiff" } : [], path]);
        var chunks = ChunksOf(await File.ReadAllBytesAsync(path)).Where(c => c.Id is "fmt " or "data" or "COMM" or "SSND").ToArray();
        File.Delete(path);
        return chunks;
    }

    /// <summary>An ID3v2 tag alone, with the frames of <see cref="Mp3"/>.</summary>
    public static async Task<byte[]> Id3(string directory, int version)
    {
        var path = await Mp3(directory, version, $"tag-{Guid.NewGuid():N}.mp3");
        var file = await File.ReadAllBytesAsync(path);
        File.Delete(path);
        return file[..(10 + (file[6] << 21 | file[7] << 14 | file[8] << 7 | file[9]))];
    }

    /// <summary>An ID3v2.3 tag of these text frames, exactly full.</summary>
    public static byte[] SmallId3(params (string Id, string Value)[] frames) => FullId3(frames.SelectMany(f => Frame(f.Id, Text(f.Value), 3)).ToArray());

    /// <summary>The same with a cover of about 300 kB, as from the shops.</summary>
    public static byte[] LargeId3(string title, int coverSize) =>
        FullId3([.. Frame("TIT2", Text(title), 3), .. Frame("APIC", [0, .. "image/jpeg"u8, 0, 3, 0, .. Enumerable.Repeat((byte)7, coverSize)], 3)]);

    private static byte[] FullId3(byte[] area)
    {
        byte[] header = [.. "ID3"u8, 3, 0, 0, 0, 0, 0, 0];
        Synchsafe(header.AsSpan(6), area.Length);
        return [.. header, .. area];
    }

    /// <summary>A WAV or AIFF with the tag of <see cref="Mp3"/> in its ID3 chunk, and an older title.</summary>
    public static async Task<string> Tagged(string directory, bool aiff, int bits)
    {
        var audio = await Audio(directory, aiff, bits);
        var id3 = new Chunk(aiff ? "ID3 " : "id3 ", await Id3(directory, 3));
        var old = aiff ? new Chunk("NAME", "Old Song"u8.ToArray()) : Info(("INAM", "Old Song"), ("ISFT", "Some App"));
        var path = Path.Combine(directory, aiff ? "a.aiff" : "a.wav");
        await File.WriteAllBytesAsync(path, ChunkFile(aiff, [.. audio, old, id3]));
        return path;
    }

    /// <summary>An MP3 with no tag, to put a built one in front of.</summary>
    private static async Task<byte[]> BareMp3(string directory)
    {
        var path = Path.Combine(directory, $"bare-{Guid.NewGuid():N}.mp3");
        await Ffmpeg([.. Tone, "-c:a", "libmp3lame", "-b:a", "64k", "-write_id3v2", "0", "-write_xing", "0", path]);
        var bytes = await File.ReadAllBytesAsync(path);
        File.Delete(path);
        return bytes;
    }

    public static async Task<string> BareMp3File(string directory)
    {
        var path = Path.Combine(directory, "bare.mp3");
        await File.WriteAllBytesAsync(path, await BareMp3(directory));
        return path;
    }

    /// <summary>An MP3 with an ID3v2 tag of the version, holding text, comment, PRIV, GEOB and picture frames.</summary>
    public static async Task<string> Mp3(string directory, int version, string name = "a.mp3", bool v1 = false, bool repeated = false, bool totals = false)
    {
        var png = await Picture(directory, "red");
        List<byte[]> frames = version == 2
            ?
            [
                Frame22("TT2", Text("Moon Song")),
                Frame22("TP1", Text("Moon Band")),
                Frame22("TAL", Text("Orbits")),
                Frame22("TYE", Text("2021")),
                Frame22("TDA", Text("1405")),
                Frame22("TCO", Text("Ambient")),
                Frame22("TRK", Text("3/12")),
                Frame22("TXX", [0, .. "MOOD"u8, 0, .. "calm"u8]),
                Frame22("COM", [0, .. "eng"u8, .. "iTunNORM"u8, 0, .. " 00001633 000013EB"u8]),
                Frame22("PIC", [0, .. "PNG"u8, 3, 0, .. png]),
                Frame22("GEO", [0, .. "application/octet-stream"u8, 0, 0, .. "Serato Markers2"u8, 0, 1, 1, 0, 0, 7]),
            ]
            :
            [
                Frame("TIT2", Text("Moon Song"), version),
                Frame("TPE1", Utf16("Moon Band ✦"), version),
                Frame("TALB", Text("Orbits"), version),
                .. (version == 4
                    ? new[] { Frame("TDRC", Text("2021-05-14"), version) }
                    : [Frame("TYER", Text("2021"), version), Frame("TDAT", Text("1405"), version)]),
                Frame("TCON", Text("Ambient"), version),
                Frame("TRCK", Text("3/12"), version),
                Frame("TPUB", Text("Tide Records"), version),
                Frame("TXXX", [0, .. "MOOD"u8, 0, .. "calm"u8], version),
                Frame("COMM", [0, .. "eng"u8, 0, .. "A comment"u8], version),
                Frame("COMM", [0, .. "eng"u8, .. "iTunNORM"u8, 0, .. " 00001633 000013EB"u8], version),
                // Binary with zero bytes, which ATL writes back cut at the first one
                Frame("PRIV", [.. "WM/MediaClassPrimaryID"u8, 0, 0xBC, 0x7D, 0x00, 0x00, 0x23, 0xE3], version),
                Frame("GEOB", [0, .. "application/octet-stream"u8, 0, 0, .. "Serato Markers2"u8, 0, 1, 1, 0, 0, 7], version),
                Frame("APIC", [0, .. "image/png"u8, 0, 3, 0, .. png], version),
            ];

        // The total in TRCK and again in a tag of its own, as some programs write it
        if (totals)
        {
            byte[] total = [0, .. "TRACKTOTAL"u8, 0, .. "12"u8];
            frames.Add(version == 2 ? Frame22("TXX", total) : Frame("TXXX", total, version));
        }
        if (repeated && version != 2)
        {
            // One label under two names with two values, two comments in two languages, a second front cover, an ISRC twice
            frames.Add(Frame("TXXX", [0, .. "LABEL"u8, 0, .. "Other Org"u8], version));
            // One tag as a frame and as a TXXX of the same name, as some programs write it
            frames.Add(Frame("TSRC", Text("XX-AAA-21-00001"), version));
            frames.Add(Frame("TXXX", [0, .. "ISRC"u8, 0, .. "XX-AAA-21-00002"u8], version));
            frames.Add(Frame("COMM", [0, .. "deu"u8, 0, .. "Ein Kommentar"u8], version));
            frames.Add(Frame("APIC", [0, .. "image/png"u8, 0, 3, .. "second"u8, 0, .. await Picture(directory, "green")], version));
        }
        var area = frames.SelectMany(f => f).Concat(new byte[256]).ToArray();
        var header = new byte[10];
        "ID3"u8.CopyTo(header);
        header[3] = (byte)version;
        Synchsafe(header.AsSpan(6), area.Length);

        var audio = await BareMp3(directory);
        var path = Path.Combine(directory, name);
        var file = header.Concat(area).Concat(audio).ToList();
        if (v1)
        {
            var tag = new byte[128];
            "TAG"u8.CopyTo(tag);
            "Moon Song"u8.CopyTo(tag.AsSpan(3));
            "Moon Band"u8.CopyTo(tag.AsSpan(33));
            "Orbits"u8.CopyTo(tag.AsSpan(63));
            "2021"u8.CopyTo(tag.AsSpan(93));
            tag[126] = 3;
            tag[127] = 255;
            file.AddRange(tag);
        }
        await File.WriteAllBytesAsync(path, file.ToArray());
        return path;
    }

    /// <summary>
    /// An ID3v2.3 tag written unsynchronised (a zero byte after each 0xFF), full to its last byte: what is read is
    /// shorter than the size in its header.
    /// </summary>
    public static async Task<string> UnsynchronisedMp3(string directory)
    {
        byte[] area = [.. Frame("TIT2", Text("Moon Song"), 3), .. Frame("PRIV", [.. "app"u8, 0, .. Enumerable.Repeat((byte)0xFF, 20)], 3)];
        return await Mp3Of(directory, area.SelectMany(b => b == 0xFF ? new byte[] { b, 0 } : [b]).ToArray(), flags: 0x80);
    }

    /// <summary>An MP3 whose picture frame ends inside its header.</summary>
    public static Task<string> DamagedPictureMp3(string directory) =>
        Mp3Of(directory, [.. Frame("TIT2", Text("Moon Song"), 3), .. Frame("APIC", [0, .. "image/png"u8, 0], 3)]);

    private static async Task<string> Mp3Of(string directory, byte[] area, byte flags = 0)
    {
        var header = new byte[10];
        "ID3"u8.CopyTo(header);
        header[3] = 3;
        header[5] = flags;
        Synchsafe(header.AsSpan(6), area.Length);
        var path = Path.Combine(directory, "a.mp3");
        await File.WriteAllBytesAsync(path, [.. header, .. area, .. await BareMp3(directory)]);
        return path;
    }

    private static byte[] Text(string text) => [0, .. Encoding.Latin1.GetBytes(text)];
    private static byte[] Utf16(string text) => [1, 0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)];

    private static byte[] Frame(string id, byte[] body, int version)
    {
        var header = new byte[10];
        Encoding.ASCII.GetBytes(id).CopyTo(header, 0);
        if (version == 4)
            Synchsafe(header.AsSpan(4), body.Length);
        else
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)body.Length);
        return [.. header, .. body];
    }

    private static byte[] Frame22(string id, byte[] body) =>
        [.. Encoding.ASCII.GetBytes(id), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body];

    private static void Synchsafe(Span<byte> b, int value)
    {
        b[0] = (byte)((value >> 21) & 0x7F);
        b[1] = (byte)((value >> 14) & 0x7F);
        b[2] = (byte)((value >> 7) & 0x7F);
        b[3] = (byte)(value & 0x7F);
    }

    private static byte[] FlacPictureBlock(byte[] png)
    {
        var mime = "image/png"u8.ToArray();
        var block = new List<byte>();
        void U32(uint v)
        {
            var b = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
            block.AddRange(b);
        }
        U32(3);
        U32((uint)mime.Length);
        block.AddRange(mime);
        U32(0);
        U32(1);
        U32(1);
        U32(24);
        U32(0);
        U32((uint)png.Length);
        block.AddRange(png);
        return block.ToArray();
    }
}
