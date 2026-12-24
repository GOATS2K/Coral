using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using CliWrap;

namespace Coral.Inference;

/// <summary>
/// Decodes a file with ffmpeg at its own sample rate, as mono or stereo 32-bit float WAV, and streams the samples
/// to a <see cref="SourceConverter"/>. ffmpeg does no resampling or mixing of mono and stereo sources: that is
/// done exactly as Essentia did it (see <see cref="SourceConverter"/>). Sources with more than two channels are
/// folded to stereo by ffmpeg; Essentia rejected those files.
/// </summary>
internal static class AudioDecoder
{
    private const int ChunkBytes = 64 * 1024;
    private const int MaxFrameBytes = 2 * sizeof(float);

    // "-map 0:a:0": the first audio stream only (skips cover art). aformat keeps mono as mono and stereo as stereo.
    private static string[] Arguments(string path) =>
    [
        "-v", "error", "-nostdin", "-threads", "1",
        "-protocol_whitelist", "file", // a "song" that is really a playlist can name web addresses; ffmpeg would open them
        "-i", path,
        "-map", "0:a:0", "-af", "aformat=sample_fmts=flt:channel_layouts=mono|stereo",
        "-c:a", "pcm_f32le", "-f", "wav", "-",
    ];

    /// <summary>A buffer large enough for one chunk plus a carried partial sample frame.</summary>
    public static byte[] CreateBuffer() => new byte[ChunkBytes + MaxFrameBytes];

    /// <param name="ffmpegPath">The ffmpeg executable ("ffmpeg" to use the PATH).</param>
    /// <exception cref="EmbeddingException">ffmpeg could not decode the file.</exception>
    public static async Task DecodeAsync(string ffmpegPath, string path, SourceConverter converter, byte[] buffer,
        CancellationToken cancellationToken)
    {
        var stdErr = new StringBuilder();
        var result = await Cli.Wrap(ffmpegPath)
            .WithArguments(Arguments(path))
            .WithValidation(CommandResultValidation.None)
            .WithStandardOutputPipe(PipeTarget.Create((stream, ct) => PumpAsync(stream, converter, buffer, ct)))
            .WithStandardErrorPipe(PipeTarget.ToStringBuilder(stdErr))
            .ExecuteAsync(cancellationToken);

        if (result.ExitCode != 0)
        {
            var reason = stdErr.Length > 0 ? stdErr.ToString().Trim() : $"exit code {result.ExitCode}";
            throw new EmbeddingException($"ffmpeg could not decode the file: {reason}");
        }

        converter.Finish();
    }

    private static async Task PumpAsync(Stream stdout, SourceConverter converter, byte[] buffer, CancellationToken ct)
    {
        // The header arrives first; read until the "data" chunk starts.
        var filled = 0;
        WavFormat? format = null;
        var dataOffset = 0;
        while (format is null)
        {
            var read = await stdout.ReadAsync(buffer.AsMemory(filled, ChunkBytes - filled), ct);
            if (read == 0) return; // no audio: ffmpeg's exit code and stderr say why
            filled += read;
            format = WavFormat.TryParse(buffer.AsSpan(0, filled), out dataOffset);
            if (format is null && filled == ChunkBytes)
                throw new EmbeddingException("ffmpeg's WAV header did not fit in the first 64 KB.");
        }

        converter.Start(format.Channels, format.SampleRate);
        var frameBytes = format.Channels * sizeof(float);
        buffer.AsSpan(dataOffset, filled - dataOffset).CopyTo(buffer);
        var carried = Deliver(buffer, filled - dataOffset, frameBytes, converter);

        int count;
        while ((count = await stdout.ReadAsync(buffer.AsMemory(carried, ChunkBytes), ct)) > 0)
            carried = Deliver(buffer, carried + count, frameBytes, converter);
    }

    /// <summary>Hands over the complete sample frames and moves the leftover bytes to the front; returns their count.</summary>
    private static int Deliver(byte[] buffer, int bytes, int frameBytes, SourceConverter converter)
    {
        var whole = bytes / frameBytes * frameBytes;
        converter.Push(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, whole)));
        var leftover = bytes - whole;
        buffer.AsSpan(whole, leftover).CopyTo(buffer);
        return leftover;
    }
}

/// <summary>The parts of a WAV header the decoder needs.</summary>
internal sealed record WavFormat(int Channels, int SampleRate)
{
    private const ushort FormatFloat = 3;
    private const ushort FormatExtensible = 0xFFFE;

    /// <summary>Parses a RIFF/WAVE header from the start of <paramref name="data"/>.</summary>
    /// <returns>The format, or null if the header is not complete yet.</returns>
    /// <exception cref="EmbeddingException">Not a 32-bit float WAV stream.</exception>
    public static WavFormat? TryParse(ReadOnlySpan<byte> data, out int dataOffset)
    {
        dataOffset = 0;
        if (data.Length < 12) return null;
        if (!data[..4].SequenceEqual("RIFF"u8) || !data[8..12].SequenceEqual("WAVE"u8))
            throw new EmbeddingException("ffmpeg did not produce a WAV stream.");

        WavFormat? format = null;
        var position = 12;
        while (position + 8 <= data.Length)
        {
            var id = data.Slice(position, 4);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position + 4, 4));

            if (id.SequenceEqual("data"u8))
            {
                if (format is null) throw new EmbeddingException("WAV stream has no format chunk before its data.");
                dataOffset = position + 8;
                return format;
            }

            // ffmpeg writes the "fmt " and "LIST" chunks with real sizes; only "data" has an unknown size on a pipe.
            var next = position + 8 + (long)size + (size & 1);
            if (next > data.Length) return null;
            if (id.SequenceEqual("fmt "u8))
                format = ParseFormat(data.Slice(position + 8, (int)size));
            position = (int)next;
        }

        return null;
    }

    private static WavFormat ParseFormat(ReadOnlySpan<byte> chunk)
    {
        var tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
        var sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]);
        if (tag == FormatExtensible && chunk.Length >= 26)
            tag = BinaryPrimitives.ReadUInt16LittleEndian(chunk[24..]);

        if (tag != FormatFloat || bits != 32)
            throw new EmbeddingException($"Expected 32-bit float WAV from ffmpeg, got format {tag} with {bits} bits.");
        return new WavFormat(channels, sampleRate);
    }
}
