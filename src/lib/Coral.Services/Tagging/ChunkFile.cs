using System.Buffers.Binary;
using System.Text;

namespace Coral.Services.Tagging;

/// <summary>
/// WAV and AIFF: a header, then chunks (a name, a size, the bytes). <see cref="Mp3File"/> reads and writes the tag in an
/// ID3 chunk. The older text tags (INFO in a WAV; NAME, AUTH and ANNO in an AIFF) get the same values, because some apps
/// read only those. Every other chunk is copied byte for byte, in its order. A file whose chunks don't add up is left out.
/// </summary>
internal sealed class ChunkFile(bool aiff) : ITagFormat
{
    /// <param name="Start">Where its name starts.</param>
    /// <param name="Body">The bytes of a chunk that holds tags; null for every other chunk.</param>
    private sealed record Chunk(string Id, long Start, long Size, byte[]? Body)
    {
        public bool IsId3 => Body != null && IsId3Name(Id);
        public long End => Start + 8 + Size;
        public long PaddedEnd => End + (Size & 1);
    }

    /// <param name="End">Where the last chunk ends; only zeros follow.</param>
    private sealed record Parsed(byte[] Head, List<Chunk> Chunks, long End);

    /// <summary>One of the older text tags: an entry of INFO, or a whole chunk of an AIFF.</summary>
    /// <param name="Stored">Its bytes in the file.</param>
    private sealed record Text(string Id, byte[] Stored)
    {
        /// <summary>Its bytes, new ones after a change; null when it goes.</summary>
        public byte[]? Data { get; set; } = Stored;
        public string Value { get; } = Decode(Stored);
    }

    /// <summary>A chunk to write: new bytes, or one of the source's.</summary>
    private sealed record Part(string Id, byte[]? Body, Chunk? Source);

    private sealed record Field(string Id, string Key);

    private const int HeadSize = 12, LargestTag = 0x0FFFFFFF + 10;

    private static readonly Mp3File Id3 = new();

    // Where a key has two names, a new entry gets the first
    private readonly Field[] _fields = aiff
        ? [new("NAME", TagKeys.Title), new("AUTH", TagKeys.Artist), new("ANNO", TagKeys.Comment)]
        :
        [
            new("INAM", TagKeys.Title), new("IART", TagKeys.Artist), new("IPRD", TagKeys.Album), new("IGNR", TagKeys.Genre),
            new("ICMT", TagKeys.Comment), new("ICRD", TagKeys.Date), new("IPRT", TagKeys.Track), new("ITRK", TagKeys.Track),
        ];

    public string Name => aiff ? "AIFF" : "WAV";

    // MARK: Chunks

    private static UnsupportedTagFormatException Refused(string why) => new(why);

    private uint Number(ReadOnlySpan<byte> bytes) =>
        aiff ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private byte[] Number(long value)
    {
        var bytes = new byte[4];
        if (aiff)
            BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)value);
        return bytes;
    }

    private static bool IsId3Name(string id) => id.Equals("ID3 ", StringComparison.OrdinalIgnoreCase);

    private static bool IsName(ReadOnlySpan<byte> id) => !id.ContainsAnyExceptInRange((byte)' ', (byte)'~');

    private static bool OnlyZeros(ReadOnlySpan<byte> bytes) => !bytes.ContainsAnyExcept((byte)0);

    private Parsed Parse(Stream stream)
    {
        if (stream.Length < HeadSize)
            throw Refused("The file is too short.");
        var head = Bytes(stream, 0, HeadSize);
        var type = Encoding.ASCII.GetString(head, 0, 4) + Encoding.ASCII.GetString(head, 8, 4);
        if (aiff ? type is not ("FORMAIFF" or "FORMAIFC") : type != "RIFFWAVE")
            throw Refused($"The file doesn't start with a header Coral writes: {type}.");

        // To the end of the file, whatever size the header says
        var chunks = new List<Chunk>();
        long position = HeadSize;
        while (position + 8 <= stream.Length)
        {
            var header = Bytes(stream, position, 8);
            if (!IsName(header.AsSpan(0, 4)))
                break;
            var chunk = new Chunk(Encoding.ASCII.GetString(header, 0, 4), position, Number(header.AsSpan(4)), null);
            if (chunk.End > stream.Length)
                throw Refused($"The chunk {chunk.Id} is longer than the file.");
            if (HoldsTags(stream, chunk))
            {
                if (chunk.Size > LargestTag)
                    throw Refused($"The chunk {chunk.Id} is too large for a tag.");
                chunk = chunk with { Body = Bytes(stream, position + 8, chunk.Size) };
            }
            chunks.Add(chunk);
            position = Math.Min(chunk.PaddedEnd, stream.Length);
        }

        // Bytes of no chunk: a wrong size before them can hide a tag behind them
        for (var at = position; at < stream.Length; at += 81920)
        {
            if (!OnlyZeros(Bytes(stream, at, Math.Min(81920, stream.Length - at))))
                throw Refused("The file has bytes that belong to no chunk.");
        }
        foreach (var id in aiff ? new[] { "COMM", "SSND" } : ["fmt ", "data"])
        {
            if (chunks.Count(c => c.Id == id) != 1)
                throw Refused($"The file doesn't have one chunk {id}.");
        }
        // ATL then finds no audio, so nothing could check the copy
        if (Number(head.AsSpan(4)) + 8L <= chunks.First(c => c.Id is "SSND" or "data").Start)
            throw Refused("The size in the header ends before the audio.");
        return new Parsed(head, chunks, position);
    }

    private bool HoldsTags(Stream stream, Chunk chunk) =>
        IsId3Name(chunk.Id)
        || (aiff
            ? _fields.Any(f => f.Id == chunk.Id)
            : chunk.Id == "LIST" && chunk.Size >= 4 && Bytes(stream, chunk.Start + 8, 4).AsSpan().SequenceEqual("INFO"u8));

    private static byte[] Bytes(Stream stream, long start, long length)
    {
        var bytes = new byte[length];
        stream.Position = start;
        stream.ReadExactly(bytes);
        return bytes;
    }

    // MARK: The ID3 chunk

    /// <summary>
    /// The tag of an ID3 chunk without the zeros after it (some programs count the pad byte in the size), and with its
    /// own size put right when it says more than the chunk holds: Mp3File then refuses it unless every frame fits.
    /// </summary>
    private static byte[] TagOf(Chunk chunk)
    {
        var body = chunk.Body!;
        if (OnlyZeros(body))
            return [];
        if (body.Length < 10 || !body.AsSpan(0, 3).SequenceEqual("ID3"u8))
            throw Refused("The ID3 chunk holds no ID3 tag.");
        var end = 10 + Mp3File.Synchsafe(body.AsSpan(6));
        if (end > body.Length)
        {
            body = [.. body];
            Mp3File.WriteSynchsafe(body.AsSpan(6), body.Length - 10);
            return body;
        }
        if (body.AsSpan(end).IndexOf("ID3"u8) >= 0)
            throw Refused("The ID3 chunk holds two tags.");
        return OnlyZeros(body.AsSpan(end)) ? body[..end] : body;
    }

    private static FileTags ReadId3(byte[] tag)
    {
        try
        {
            return Id3.Read(new MemoryStream(tag));
        }
        catch (InvalidDataException e)
        {
            throw Refused(e.Message);
        }
    }

    private static byte[] WriteId3(byte[] tag, IReadOnlyDictionary<string, string?> changes, CoverChange? cover)
    {
        var target = new MemoryStream();
        Id3.Write(new MemoryStream(tag), target, new TagChanges(changes, cover));
        return target.ToArray();
    }

    /// <summary>
    /// The changes to the last ID3 chunk (the one the scan reads): each known tag it lacks, from the other ID3 chunk or
    /// else from the older text tags, then what the user changed.
    /// </summary>
    private Dictionary<string, string?> Filled(List<byte[]> id3, List<Text> texts, IReadOnlyDictionary<string, string?> changes)
    {
        var tags = ReadId3(id3.LastOrDefault([]));
        var result = new Dictionary<string, string?>();
        void Fill(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && string.IsNullOrWhiteSpace(tags[key]))
                result.TryAdd(key, value);
        }
        foreach (var other in id3.SkipLast(1).Reverse())
        {
            foreach (var tag in ReadId3(other).Tags.Where(t => TagKeys.Known.Contains(t.Key)))
                Fill(tag.Key, tag.Value);
        }
        foreach (var group in texts.GroupBy(t => t.Id))
        {
            var key = KeyOf(group.Key);
            var value = Joined(group);
            if (key == TagKeys.Track)
            {
                var parts = value.Split('/', 2, StringSplitOptions.TrimEntries);
                Fill(TagKeys.TrackTotal, parts.ElementAtOrDefault(1));
                value = parts[0];
            }
            if (key != null)
                Fill(key, key == TagKeys.Date ? DateOf(value) : value);
        }
        foreach (var (key, value) in changes)
            result[key] = value;
        return result;
    }

    /// <summary>The date in "2003-01-30 03:28:45 UTC"; any other text as it is.</summary>
    private static string DateOf(string text) =>
        text.Length > 10 && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", out _) ? text[..10] : text;

    // MARK: The older text tags

    private static string Decode(byte[] data)
    {
        var end = data.AsSpan().IndexOf((byte)0);
        var text = end < 0 ? data : data[..end];
        return (System.Text.Unicode.Utf8.IsValid(text) ? Encoding.UTF8 : Encoding.Latin1).GetString(text).Trim();
    }

    private string? KeyOf(string id) => _fields.FirstOrDefault(f => f.Id == id)?.Key;

    private static string Joined(IEnumerable<Text> texts) =>
        string.Join("; ", texts.Select(t => t.Value).Where(v => v.Length > 0).Distinct());

    private List<Text> TextsOf(Chunk chunk) => aiff ? [new Text(chunk.Id, chunk.Body!)] : InfoEntries(chunk.Body!);

    /// <summary>
    /// The entries of INFO. Some programs leave out the pad byte after an odd entry: it is read so when all the rest
    /// then fits. That is found from the end: for each place, where the entry there ends, or -1 when nothing fits.
    /// </summary>
    private List<Text> InfoEntries(byte[] body)
    {
        var next = new int[body.Length + 1];
        var zeros = true;
        for (var at = body.Length; at >= 4; at--)
        {
            zeros = zeros && (at == body.Length || body[at] == 0);
            next[at] = zeros ? body.Length : -1;
            if (zeros || at + 8 > body.Length || !IsName(body.AsSpan(at, 4)))
                continue;
            var end = at + 8 + (long)Number(body.AsSpan(at + 4));
            if ((end & 1) != (at & 1) && end < body.Length && next[end + 1] >= 0)
                next[at] = (int)end + 1;
            else if (end <= body.Length && next[end] >= 0)
                next[at] = (int)end;
        }
        if (next[4] < 0)
            throw Refused("The entries of INFO don't fit.");

        var entries = new List<Text>();
        for (var at = 4; at < body.Length && body[at] != 0; at = next[at])
            entries.Add(new Text(Encoding.ASCII.GetString(body, at, 4), body.AsSpan(at + 8, (int)Number(body.AsSpan(at + 4))).ToArray()));
        return entries;
    }

    /// <summary>Whether an old date only says more than the new one ("2021-05-14" and "2021"), and nobody changed the date.</summary>
    private static bool IsFullerDate(string key, string old, string value, TagChanges changes) =>
        key == TagKeys.Date && !changes.Tags.ContainsKey(key) && old.StartsWith(value, StringComparison.Ordinal);

    /// <summary>Gives the older text tags the file's values. One that already has its value keeps its bytes.</summary>
    private void Update(List<Text> texts, FileTags tags, TagChanges changes)
    {
        foreach (var group in texts.GroupBy(t => t.Id))
        {
            if (KeyOf(group.Key) is not { } key)
                continue;
            var old = Joined(group);
            var value = tags[key]?.Trim() ?? "";
            if (key == TagKeys.Track && value.Length > 0 && old.Contains('/') && tags[TagKeys.TrackTotal] is { Length: > 0 } total)
                value += $"/{total}";
            if (old == value || (value.Length > 0 && IsFullerDate(key, old, value, changes)))
                continue;
            foreach (var text in group)
                text.Data = null;
            if (value.Length > 0)
                group.First().Data = Encode(value);
        }
    }

    /// <summary>
    /// ID3 may store a genre as a code: "(17)", "(17)Rock" and "17" are Rock. Only codes at the start count, so
    /// "Bass (UK)" stays as it is. The names are ATL's, as the scan shows them.
    /// </summary>
    private static string GenreNames(string text)
    {
        var names = new List<string>();
        foreach (var genre in text.Split("; "))
        {
            var rest = genre.Trim();
            while (rest.StartsWith('(') && rest.IndexOf(')') is var end and > 0 && NameOf(rest[1..end]) is { } name)
            {
                names.Add(name);
                rest = rest[(end + 1)..].Trim();
            }
            if (rest.Length > 0)
                names.Add(NameOf(rest) ?? rest);
        }
        return string.Join("; ", names.Distinct(StringComparer.OrdinalIgnoreCase));

        static string? NameOf(string code) =>
            code.All(char.IsAsciiDigit) && int.TryParse(code, out var number) ? ATL.AudioData.IO.ID3v1.MusicGenre.ElementAtOrDefault(number) : null;
    }

    // INFO's texts end with a zero byte; an AIFF's are as long as their chunk
    private byte[] Encode(string value) => aiff ? Encoding.UTF8.GetBytes(value) : [.. Encoding.UTF8.GetBytes(value), 0];

    /// <summary>New INFO entries for the tags that have none.</summary>
    private IEnumerable<Text> Missing(List<Text> texts, FileTags tags) =>
        from field in _fields.DistinctBy(f => f.Key)
        where !texts.Any(t => t.Data != null && KeyOf(t.Id) == field.Key) && !string.IsNullOrWhiteSpace(tags[field.Key])
        select new Text(field.Id, Encode(tags[field.Key]!.Trim()));

    private byte[] InfoBytes(IEnumerable<Text> entries) =>
        [.. "INFO"u8, .. entries.Where(e => e.Data != null).SelectMany(e =>
            (byte[])[.. Encoding.ASCII.GetBytes(e.Id), .. Number(e.Data!.Length), .. e.Data, .. new byte[e.Data.Length & 1]])];

    // MARK: Reading

    public FileTags Read(Stream stream)
    {
        var chunks = Parse(stream).Chunks.Where(c => c.Body != null).ToList();
        var id3 = chunks.Where(c => c.IsId3).Select(TagOf).ToList();
        var texts = chunks.Where(c => !c.IsId3).SelectMany(TextsOf).ToList();
        var last = id3.LastOrDefault([]);
        var filled = Filled(id3, texts, new Dictionary<string, string?>());
        var tags = ReadId3(filled.Count > 0 ? WriteId3(last, filled, null) : last);

        // What no save changes: also the frames and pictures of the other ID3 chunk, and bytes after a tag
        var appData = tags.AppData.ToList();
        foreach (var other in id3.SkipLast(1).Select(ReadId3))
        {
            appData.AddRange(other.AppData);
            appData.AddRange(CoverPlace.Put(other.Pictures, p => p.Type, null).Select(p => new AppDataEntry($"APIC:{p.Type}", p.Data)));
        }
        appData.AddRange(id3.Where(t => t.Length > 0 && t.Length > 10 + Mp3File.Synchsafe(t.AsSpan(6)))
            .Select(t => new AppDataEntry("After the ID3 tag", Encoding.ASCII.GetBytes(Id3.AudioDigest(new MemoryStream(t))))));
        appData.AddRange(texts.Where(t => KeyOf(t.Id) == null).Select(t => new AppDataEntry(t.Id, t.Data!)));
        return tags with { AppData = appData };
    }

    // MARK: Writing

    public void Write(Stream source, Stream target, TagChanges changes)
    {
        var parsed = Parse(source);
        var id3 = parsed.Chunks.Where(c => c.IsId3).ToDictionary(c => c, TagOf);
        var texts = parsed.Chunks.Where(c => c is { Body: not null, IsId3: false }).ToDictionary(c => c, TextsOf);
        var allTexts = texts.Values.SelectMany(t => t).ToList();

        var last = parsed.Chunks.LastOrDefault(c => c.IsId3);
        var filled = Filled(id3.Values.ToList(), allTexts, changes.Tags);
        var newLast = WriteId3(last == null ? [] : id3[last], filled, changes.Cover);
        var tags = ReadId3(newLast);
        // The other places get the genre's name: INFO has no codes
        tags = tags with { Tags = tags.Tags.Select(t => t.Key == TagKeys.Genre ? t with { Value = GenreNames(t.Value) } : t).ToList() };
        Update(allTexts, tags, changes);
        var missing = aiff ? [] : Missing(allTexts, tags).ToList();

        var parts = new List<Part>();
        foreach (var chunk in parsed.Chunks)
        {
            if (chunk == last)
                parts.Add(new Part(chunk.Id, newLast, null));
            else if (chunk.IsId3)
                parts.Add(new Part(chunk.Id, WriteOther(chunk, id3[chunk], tags, changes), null));
            else if (!texts.TryGetValue(chunk, out var own))
                parts.Add(new Part(chunk.Id, null, chunk));
            else if (aiff)
            {
                if (own[0].Data is { } data)
                    parts.Add(new Part(chunk.Id, data, null));
            }
            else
            {
                var changed = own.Any(t => t.Data != t.Stored) || missing.Count > 0;
                parts.Add(new Part(chunk.Id, changed ? InfoBytes(own.Concat(missing)) : chunk.Body, null));
                missing = [];
            }
        }
        // New chunks go to the end, INFO before the ID3 chunks there: Windows reads INFO only so
        if (missing.Count > 0)
            parts.Insert(parts.FindLastIndex(p => !IsId3Name(p.Id)) + 1, new Part("LIST", InfoBytes(missing), null));
        if (last == null)
            parts.Add(new Part(aiff ? "ID3 " : "id3 ", newLast, null));

        var size = 4 + parts.Sum(p => 8 + Padded(p.Body?.Length ?? p.Source!.Size));
        if (size > uint.MaxValue)
            throw Refused("The file would be larger than 4 GB.");
        WriteHead(target, parsed, Number(size));
        foreach (var part in parts)
        {
            if (part.Body == null)
            {
                CopyChunk(source, target, part.Source!);
                continue;
            }
            target.Write(Encoding.ASCII.GetBytes(part.Id));
            target.Write(Number(part.Body.Length));
            target.Write(part.Body);
            target.Write(new byte[part.Body.Length & 1]);
        }
        Mp3File.CopyRange(source, target, parsed.End, source.Length);
    }

    /// <summary>
    /// An ID3 chunk before the last one: the change, and the file's values for the known tags it holds, so no app that
    /// reads this one shows an old title.
    /// </summary>
    private static byte[] WriteOther(Chunk chunk, byte[] tag, FileTags tags, TagChanges changes)
    {
        var own = ReadId3(tag).Tags
            .Where(t => TagKeys.Known.Contains(t.Key) && tags[t.Key] is { Length: > 0 } value
                        && value != (t.Key == TagKeys.Genre ? GenreNames(t.Value) : t.Value)
                        && !IsFullerDate(t.Key, t.Value, value, changes))
            .ToDictionary(t => t.Key, t => tags[t.Key]);
        foreach (var (key, value) in changes.Tags)
            own[key] = value;
        return own.Count > 0 || changes.Cover != null ? WriteId3(tag, own, changes.Cover) : chunk.Body!;
    }

    private static long Padded(long size) => size + (size & 1);

    private static void WriteHead(Stream target, Parsed parsed, ReadOnlySpan<byte> size)
    {
        target.Write(parsed.Head.AsSpan(0, 4));
        target.Write(size);
        target.Write(parsed.Head.AsSpan(8));
    }

    /// <summary>The chunk as it is, with the pad byte an odd last chunk may lack.</summary>
    private static void CopyChunk(Stream source, Stream target, Chunk chunk)
    {
        var end = Math.Min(chunk.PaddedEnd, source.Length);
        Mp3File.CopyRange(source, target, chunk.Start, end);
        target.Write(new byte[chunk.PaddedEnd - end]);
    }

    // MARK: Undo

    /// <summary>The size in the file's header, then each tag chunk as stored: its place among the chunks, its length, its bytes.</summary>
    public byte[] Snapshot(Stream stream)
    {
        var parsed = Parse(stream);
        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result);
        writer.Write(parsed.Head, 4, 4);
        for (var i = 0; i < parsed.Chunks.Count; i++)
        {
            if (parsed.Chunks[i] is not { Body: not null } chunk)
                continue;
            var bytes = Bytes(stream, chunk.Start, Math.Min(chunk.PaddedEnd, stream.Length) - chunk.Start);
            writer.Write(i);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
        return result.ToArray();
    }

    public void Restore(Stream source, Stream target, byte[] snapshot)
    {
        var parsed = Parse(source);
        using var kept = new BinaryReader(new MemoryStream(snapshot));
        WriteHead(target, parsed, kept.ReadBytes(4));
        var others = new Queue<Chunk>(parsed.Chunks.Where(c => c.Body == null));
        var place = 0;
        while (kept.BaseStream.Position < snapshot.Length)
        {
            for (var next = kept.ReadInt32(); place < next; place++)
                CopyChunk(source, target, others.Dequeue());
            target.Write(kept.ReadBytes(kept.ReadInt32()));
            place++;
        }
        foreach (var chunk in others)
            CopyChunk(source, target, chunk);
        Mp3File.CopyRange(source, target, parsed.End, source.Length);
    }

    // MARK: The audio

    /// <summary>Every chunk without tags (its name, size and bytes, in order) and the zeros at the end.</summary>
    public string AudioDigest(Stream stream)
    {
        var parsed = Parse(stream);
        var digests = parsed.Chunks.Where(c => c.Body == null).Select(c => StreamCompare.Digest(stream, c.Start, c.End))
            .Append(StreamCompare.Digest(stream, parsed.End, stream.Length));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(string.Concat(digests))));
    }

    public bool SameAudio(Stream a, Stream b) => AudioDigest(a) == AudioDigest(b);

    /// <summary>ATL works a WAV's length out from the size in its header, so a wrong one gives a wrong length.</summary>
    public double? LengthMs(Stream stream)
    {
        var parsed = Parse(stream);
        if (aiff || Number(parsed.Head.AsSpan(4)) + 8L == stream.Length)
            return null;
        var format = Bytes(stream, parsed.Chunks.First(c => c.Id == "fmt ").Start + 8, 12);
        return parsed.Chunks.First(c => c.Id == "data").Size * 1000.0 / Number(format.AsSpan(8));
    }
}
