using System.Buffers.Binary;

namespace Coral.Services.Tagging;

/// <summary>Reads numbers and byte runs from a block in order; a run past the end is a damaged block.</summary>
internal sealed class ByteReader(byte[] data)
{
    public int Position { get; private set; }

    public uint UInt32LittleEndian() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public uint UInt32BigEndian() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

    public byte[] Bytes(uint length) => Take(length).ToArray();

    public void Skip(int length) => Take((uint)length);

    public byte[] Rest() => data[Position..];

    private ReadOnlySpan<byte> Take(uint length)
    {
        if (length > data.Length - Position)
            throw new InvalidDataException("A tag block ends early.");
        var span = data.AsSpan(Position, (int)length);
        Position += (int)length;
        return span;
    }
}
