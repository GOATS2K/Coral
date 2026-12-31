using System.Buffers.Binary;

namespace Coral.Desktop.Services.Cd;

/// <summary>The audio on a CD: 44.1 kHz, 16-bit, stereo, in sectors of 1/75 second.</summary>
internal static class CdAudio
{
    public const int Sector = 2352;
    public const int SectorsPerSecond = 75;
    /// <summary>What an 80 minute CD-R holds (79:57).</summary>
    public const int Capacity = (79 * 60 + 57) * SectorsPerSecond;

    /// <summary>
    /// Writes the audio of a 24-bit WAV as whole sectors, at the levels it has. 16-bit music in it comes out bit for bit.
    /// The rest gets dither (triangular, one 16-bit step), so quiet parts fade out into noise, never into distortion.
    /// </summary>
    /// <param name="pause">Seconds of silence after it.</param>
    /// <returns>How many sectors it wrote.</returns>
    public static int Write(Stream wav, Stream to, int pause)
    {
        var (start, length) = FindAudio(wav);
        var dither = !Is16Bit(wav, start, length);
        var random = new Random(1);
        var from = new byte[6 * 8192];
        var samples = new byte[4 * 8192];
        long written = 0;
        wav.Position = start;
        for (var left = length; left > 0;)
        {
            var got = wav.ReadAtLeast(from.AsSpan(0, (int)Math.Min(from.Length, left)), 6, throwOnEndOfStream: false) / 6 * 6;
            if (got == 0) break;
            for (var i = 0; i < got / 3; i++)
            {
                var sample = from[i * 3] | from[i * 3 + 1] << 8 | (sbyte)from[i * 3 + 2] << 16;
                if (dither) sample += random.Next(256) + random.Next(256) - 255 + 128;
                BinaryPrimitives.WriteInt16LittleEndian(samples.AsSpan(i * 2), (short)Math.Clamp(sample >> 8, short.MinValue, short.MaxValue));
            }
            to.Write(samples, 0, got / 3 * 2);
            written += got / 3 * 2;
            wav.Position = start + length - (left -= got);
        }
        var sectors = (int)((written + Sector - 1) / Sector) + pause * SectorsPerSecond;
        to.Write(new byte[(long)sectors * Sector - written]);
        return sectors;
    }

    private static bool Is16Bit(Stream wav, long start, long length)
    {
        wav.Position = start;
        var part = new byte[3 * 16384];
        for (var left = length; left > 0;)
        {
            var got = wav.ReadAtLeast(part.AsSpan(0, (int)Math.Min(part.Length, left)), 1, throwOnEndOfStream: false);
            if (got == 0) break;
            got = got < 3 ? got : got / 3 * 3;
            for (var i = 0; i < got; i += 3)
                if (part[i] != 0) return false;
            wav.Position = start + length - (left -= got);
        }
        return true;
    }

    private record Audio(long Start, long Length);

    private static Audio FindAudio(Stream wav)
    {
        Span<byte> head = stackalloc byte[12];
        wav.Position = 0;
        wav.ReadExactly(head);
        if (!head[..4].SequenceEqual("RIFF"u8) || !head[8..].SequenceEqual("WAVE"u8)) throw new InvalidDataException("Not a WAV file.");
        var chunk = head[..8];
        Span<byte> format = stackalloc byte[16];
        while (true)
        {
            wav.ReadExactly(chunk);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            var at = wav.Position;
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                wav.ReadExactly(format);
                var (channels, rate, bits) = (BinaryPrimitives.ReadInt16LittleEndian(format[2..]), BinaryPrimitives.ReadInt32LittleEndian(format[4..]), BinaryPrimitives.ReadInt16LittleEndian(format[14..]));
                if (channels != 2 || rate != 44100 || bits != 24) throw new InvalidDataException($"{channels} channels, {rate} Hz, {bits} bits.");
            }
            else if (chunk[..4].SequenceEqual("data"u8)) return new Audio(at, Math.Min(size, wav.Length - at) / 6 * 6);
            wav.Position = at + size + size % 2;
        }
    }
}
