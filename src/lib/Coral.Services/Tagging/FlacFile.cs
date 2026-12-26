using System.Buffers.Binary;
using System.Text;

namespace Coral.Services.Tagging;

/// <summary>A FLAC picture block (also the body of an Ogg METADATA_BLOCK_PICTURE).</summary>
internal static class FlacPicture
{
    public static FilePicture Parse(byte[] body)
    {
        var reader = new ByteReader(body);
        var type = (int)reader.UInt32BigEndian();
        var mime = Encoding.ASCII.GetString(reader.Bytes(reader.UInt32BigEndian()));
        var description = Encoding.UTF8.GetString(reader.Bytes(reader.UInt32BigEndian()));
        reader.Skip(16); // width, height, colour depth, colours used
        var data = reader.Bytes(reader.UInt32BigEndian());
        return new FilePicture(type, mime, description, data);
    }

    public static byte[] ToBytes(FilePicture picture)
    {
        using var stream = new MemoryStream();
        void Number(int value)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }
        void Part(byte[] bytes)
        {
            Number(bytes.Length);
            stream.Write(bytes);
        }
        Number(picture.Type);
        Part(Encoding.ASCII.GetBytes(picture.Mime));
        Part(Encoding.UTF8.GetBytes(picture.Description));
        Number(picture.Width);
        Number(picture.Height);
        Number(24); // colour depth
        Number(0); // colours used: none, it has no palette
        Part(picture.Data);
        return stream.ToArray();
    }
}

/// <summary>
/// FLAC: "fLaC", then metadata blocks, then the audio frames. A save writes the blocks again, with the changed Vorbis
/// comment and pictures, and copies the audio byte for byte. Padding takes up the change in size when it can, so the
/// audio keeps its place.
/// </summary>
internal sealed class FlacFile : ITagFormat
{
    private const int StreamInfo = 0, Padding = 1, Comment = 4, Picture = 6;

    private record Block(int Type, byte[] Body);

    private record Parsed(List<Block> Blocks, long AudioStart);

    public string Name => "FLAC";

    private static Parsed Parse(Stream stream)
    {
        stream.Position = 0;
        var head = new byte[4];
        stream.ReadExactly(head);
        if (!head.AsSpan().SequenceEqual("fLaC"u8))
            throw new UnsupportedTagFormatException("The file doesn't start with a FLAC header.");

        var blocks = new List<Block>();
        var header = new byte[4];
        var last = false;
        while (!last)
        {
            stream.ReadExactly(header);
            last = (header[0] & 0x80) != 0;
            var type = header[0] & 0x7F;
            var length = (header[1] << 16) | (header[2] << 8) | header[3];
            if (stream.Position + length > stream.Length)
                throw new InvalidDataException("A FLAC block is longer than the file.");
            var body = new byte[length];
            stream.ReadExactly(body);
            blocks.Add(new Block(type, body));
        }
        if (blocks.Count == 0 || blocks[0].Type != StreamInfo)
            throw new InvalidDataException("The FLAC file has no STREAMINFO block first.");
        if (blocks.Count(b => b.Type == Comment) > 1)
            throw new UnsupportedTagFormatException("The FLAC file has two comment blocks.");
        return new Parsed(blocks, stream.Position);
    }

    public FileTags Read(Stream stream)
    {
        var parsed = Parse(stream);
        var comment = parsed.Blocks.FirstOrDefault(b => b.Type == Comment);
        var comments = comment == null ? null : VorbisComments.Parse(comment.Body, out _);
        var pictures = parsed.Blocks.Where(b => b.Type == Picture).Select(b => FlacPicture.Parse(b.Body)).ToList();
        var appData = comments?.AppData() ?? [];
        appData.AddRange(parsed.Blocks.Where(b => b.Type == 2).Select(b => new AppDataEntry("APPLICATION", b.Body)));
        return new FileTags(comments?.View() ?? [], appData, pictures);
    }

    public void Write(Stream source, Stream target, TagChanges changes)
    {
        var parsed = Parse(source);
        var blocks = parsed.Blocks.ToList();

        if (changes.Tags.Count > 0)
        {
            var index = blocks.FindIndex(b => b.Type == Comment);
            var comments = index >= 0
                ? VorbisComments.Parse(blocks[index].Body, out _)
                : new VorbisComments { Vendor = Encoding.UTF8.GetBytes("Coral"), Entries = [] };
            comments.Apply(changes.Tags);
            var block = new Block(Comment, comments.ToBytes([]));
            if (index >= 0)
                blocks[index] = block;
            else
                blocks.Insert(1, block);
        }

        if (changes.Cover is { } cover)
            blocks = CoverPlace.Put(blocks, b => b.Type == Picture ? FlacPicture.Parse(b.Body).Type : null,
                cover.Picture is { } picture ? new Block(Picture, FlacPicture.ToBytes(picture)) : null);

        // Padding takes up the change, so the audio stays where it was; without enough, the padding stays as it was
        var oldSize = parsed.Blocks.Sum(b => 4 + b.Body.Length);
        var newSize = blocks.Sum(b => 4 + b.Body.Length);
        var padding = blocks.FindIndex(b => b.Type == Padding);
        if (padding >= 0 && newSize != oldSize)
        {
            var length = blocks[padding].Body.Length - (newSize - oldSize);
            // Space a removed long tag freed is given back when it is over 1 MB: the padding stays as it was
            if (length > TagSpace.GiveBackOver && length > blocks[padding].Body.Length)
                length = blocks[padding].Body.Length;
            if (length >= 0)
                blocks[padding] = new Block(Padding, new byte[length]);
        }

        foreach (var block in blocks)
        {
            if (block.Body.Length > 0xFFFFFF)
                throw new InvalidDataException("A FLAC block can hold 16 MB at most.");
        }

        target.Write("fLaC"u8);
        var header = new byte[4];
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            header[0] = (byte)(block.Type | (i == blocks.Count - 1 ? 0x80 : 0));
            header[1] = (byte)(block.Body.Length >> 16);
            header[2] = (byte)(block.Body.Length >> 8);
            header[3] = (byte)block.Body.Length;
            target.Write(header);
            target.Write(block.Body);
        }
        source.Position = parsed.AudioStart;
        source.CopyTo(target);
    }

    public byte[] Snapshot(Stream stream)
    {
        var parsed = Parse(stream);
        var bytes = new byte[parsed.AudioStart - 4];
        stream.Position = 4;
        stream.ReadExactly(bytes);
        return bytes;
    }

    public void Restore(Stream source, Stream target, byte[] snapshot)
    {
        var parsed = Parse(source);
        target.Write("fLaC"u8);
        target.Write(snapshot);
        source.Position = parsed.AudioStart;
        source.CopyTo(target);
    }

    public string AudioDigest(Stream stream) => StreamCompare.Digest(stream, Parse(stream).AudioStart, stream.Length);

    public bool SameAudio(Stream a, Stream b) =>
        StreamCompare.SameTail(a, Parse(a).AudioStart, b, Parse(b).AudioStart);
}
