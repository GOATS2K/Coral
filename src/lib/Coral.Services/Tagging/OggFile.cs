using System.Buffers.Binary;

namespace Coral.Services.Tagging;

/// <summary>
/// Ogg Vorbis and Opus: the tags are the second header packet. A save writes the first page as it was, new pages for
/// the comment packet (and Vorbis's setup packet, which shares them), then every audio page with its data byte for
/// byte; only a page's number and checksum change when the header takes more or fewer pages.
/// </summary>
internal sealed class OggFile : ITagFormat
{
    private const byte Continued = 0x01;

    private sealed record Page(byte Flags, long Granule, uint Serial, uint Sequence, byte[] Segments, byte[] Data, long Start, long End);

    private sealed record Headers(List<Page> Pages, List<byte[]> Packets, bool Opus, long AudioStart);

    public string Name => "Ogg";

    private static Page? ReadPage(Stream stream)
    {
        var start = stream.Position;
        var head = new byte[27];
        var read = stream.ReadAtLeast(head, 27, throwOnEndOfStream: false);
        if (read == 0)
            return null;
        if (read < 27 || !head.AsSpan(0, 4).SequenceEqual("OggS"u8) || head[4] != 0)
            throw new InvalidDataException("An Ogg page is damaged.");
        var segments = new byte[head[26]];
        stream.ReadExactly(segments);
        var data = new byte[segments.Sum(s => s)];
        stream.ReadExactly(data);
        return new Page(head[5], BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(6)), BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(14)),
            BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(18)), segments, data, start, stream.Position);
    }

    private static Headers ParseHeaders(Stream stream)
    {
        stream.Position = 0;
        var pages = new List<Page>();
        var packets = new List<byte[]>();
        var packet = new MemoryStream();
        bool? opus = null;
        while (opus == null || packets.Count < (opus.Value ? 2 : 3))
        {
            var page = ReadPage(stream) ?? throw new InvalidDataException("The Ogg file ends inside its headers.");
            if (pages.Count > 0 && page.Serial != pages[0].Serial)
                throw new UnsupportedTagFormatException("The Ogg file holds more than one stream.");
            pages.Add(page);
            var offset = 0;
            foreach (var size in page.Segments)
            {
                packet.Write(page.Data, offset, size);
                offset += size;
                if (size < 255)
                {
                    packets.Add(packet.ToArray());
                    packet.SetLength(0);
                    if (packets.Count == 1)
                    {
                        opus = packets[0].AsSpan().StartsWith("OpusHead"u8) ? true
                            : packets[0].AsSpan().StartsWith("\u0001vorbis"u8) ? false
                            : throw new UnsupportedTagFormatException("Coral writes Ogg Vorbis and Opus only.");
                    }
                }
            }
        }
        if (packet.Length > 0 || packets.Count > (opus.Value ? 2 : 3))
            throw new UnsupportedTagFormatException("The Ogg headers don't end with their page.");
        if (pages[0].Segments.Length != 1 || packets[0].Length != pages[0].Data.Length)
            throw new UnsupportedTagFormatException("The first Ogg page holds more than its header.");
        var comment = packets[1];
        var magic = opus.Value ? "OpusTags"u8 : "\u0003vorbis"u8;
        if (!comment.AsSpan().StartsWith(magic))
            throw new InvalidDataException("The Ogg comment header is missing.");
        return new Headers(pages, packets, opus.Value, stream.Position);
    }

    private static int MagicLength(bool opus) => opus ? 8 : 7;

    private static VorbisComments Comments(Headers headers, out byte[] rest) =>
        VorbisComments.Parse(headers.Packets[1][MagicLength(headers.Opus)..], out rest);

    public FileTags Read(Stream stream)
    {
        var headers = ParseHeaders(stream);
        var comments = Comments(headers, out _);
        return new FileTags(comments.View(), comments.AppData(), comments.Pictures());
    }

    public void Write(Stream source, Stream target, TagChanges changes) => Write(source, target, headers =>
    {
        var comments = Comments(headers, out var rest);
        comments.Apply(changes.Tags);
        if (changes.Cover is { } cover)
            comments.ApplyCover(cover);
        var magic = headers.Packets[1].AsSpan(0, MagicLength(headers.Opus)).ToArray();
        return magic.Concat(comments.ToBytes(rest)).ToArray();
    });

    /// <summary>The comment packet, as stored.</summary>
    public byte[] Snapshot(Stream stream) => ParseHeaders(stream).Packets[1];

    public void Restore(Stream source, Stream target, byte[] snapshot) => Write(source, target, _ => snapshot);

    private static void Write(Stream source, Stream target, Func<Headers, byte[]> commentPacket)
    {
        var headers = ParseHeaders(source);
        // Only one stream: a page of another one after the headers means a file Coral doesn't write
        source.Position = headers.AudioStart;
        var serial = headers.Pages[0].Serial;
        var audio = new List<Page>();
        while (ReadPage(source) is { } page)
        {
            if (page.Serial != serial)
                throw new UnsupportedTagFormatException("The Ogg file holds more than one stream.");
            audio.Add(page);
        }

        var packet = commentPacket(headers);

        var first = headers.Pages[0];
        WritePage(target, first with { });
        var packets = new List<byte[]> { packet };
        packets.AddRange(headers.Packets.Skip(2));
        var sequence = first.Sequence + 1;
        foreach (var page in Paginate(packets, serial, sequence))
        {
            WritePage(target, page);
            sequence = page.Sequence + 1;
        }
        foreach (var page in audio)
            WritePage(target, page with { Sequence = sequence++ });
    }

    /// <summary>Header packets in pages: at most 255 segments each, a packet that goes on marks the next page.</summary>
    private static IEnumerable<Page> Paginate(List<byte[]> packets, uint serial, uint sequence)
    {
        var segments = new List<byte>();
        var data = new MemoryStream();
        var continued = false;
        foreach (var packet in packets)
        {
            var offset = 0;
            while (true)
            {
                var size = Math.Min(255, packet.Length - offset);
                segments.Add((byte)size);
                data.Write(packet, offset, size);
                offset += size;
                var ends = size < 255;
                if (segments.Count == 255)
                {
                    // A page where no packet ends has granule -1
                    yield return new Page(continued ? Continued : (byte)0, ends ? 0 : -1, serial, sequence++, segments.ToArray(), data.ToArray(), 0, 0);
                    continued = !ends;
                    segments.Clear();
                    data.SetLength(0);
                }
                if (ends)
                    break;
            }
        }
        if (segments.Count > 0)
            yield return new Page(continued ? Continued : (byte)0, 0, serial, sequence, segments.ToArray(), data.ToArray(), 0, 0);
    }

    private static void WritePage(Stream target, Page page)
    {
        var bytes = new byte[27 + page.Segments.Length + page.Data.Length];
        "OggS"u8.CopyTo(bytes);
        bytes[5] = page.Flags;
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(6), page.Granule);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(14), page.Serial);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(18), page.Sequence);
        bytes[26] = (byte)page.Segments.Length;
        page.Segments.CopyTo(bytes, 27);
        page.Data.CopyTo(bytes, 27 + page.Segments.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22), OggCrc.Compute(bytes));
        target.Write(bytes);
    }

    /// <summary>The audio pages' data, flags and positions (not their numbers, which a longer header moves).</summary>
    public string AudioDigest(Stream stream)
    {
        stream.Position = ParseHeaders(stream).AudioStart;
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var head = new byte[13];
        while (ReadPage(stream) is { } page)
        {
            head[0] = page.Flags;
            BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(1), page.Granule);
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(9), page.Serial);
            sha.AppendData(head);
            sha.AppendData(page.Segments);
            sha.AppendData(page.Data);
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>The audio pages: the same data, flags, positions and stream, page for page. Numbers may differ.</summary>
    public bool SameAudio(Stream a, Stream b)
    {
        a.Position = ParseHeaders(a).AudioStart;
        b.Position = ParseHeaders(b).AudioStart;
        while (true)
        {
            var x = ReadPage(a);
            var y = ReadPage(b);
            if (x == null || y == null)
                return x == null && y == null;
            if (x.Flags != y.Flags || x.Granule != y.Granule || x.Serial != y.Serial
                || !x.Segments.AsSpan().SequenceEqual(y.Segments) || !x.Data.AsSpan().SequenceEqual(y.Data))
                return false;
        }
    }
}

/// <summary>Ogg's page checksum: CRC-32 with polynomial 0x04C11DB7, not reflected, starting at 0.</summary>
internal static class OggCrc
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        var r = (uint)i << 24;
        for (var bit = 0; bit < 8; bit++)
            r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
        return r;
    }).ToArray();

    /// <summary>The checksum of a whole page, with its checksum field counted as zero.</summary>
    public static uint Compute(ReadOnlySpan<byte> page)
    {
        uint crc = 0;
        for (var i = 0; i < page.Length; i++)
        {
            var value = i is >= 22 and < 26 ? (byte)0 : page[i];
            crc = (crc << 8) ^ Table[(byte)(crc >> 24) ^ value];
        }
        return crc;
    }
}
