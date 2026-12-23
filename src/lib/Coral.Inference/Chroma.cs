namespace Coral.Inference;

/// <summary>
/// A track's fingerprint for finding it in a mix: its CENS chroma (<see cref="ChromaExtractor"/>), every 4 frames
/// averaged (2.69 frames a second), each frame 12 bytes from 0 to <see cref="Chroma.Levels"/>. About 10 KB for 5 min.
/// </summary>
/// <param name="Version">The method's version (<see cref="Chroma.Version"/>): a fingerprint of another version is made again.</param>
public sealed record ChromaFingerprint(byte[] Frames, int Version)
{
    public int FrameCount => Frames.Length / Chroma.Bins;
}

/// <summary>A mix's CENS chroma at the full rate (<see cref="Chroma.FrameRate"/>), 12 floats a frame, each of length 1 or 0.</summary>
public sealed record MixChroma(float[] Frames)
{
    public int FrameCount => Frames.Length / Chroma.Bins;
    public double DurationSeconds => FrameCount / Chroma.FrameRate;
}

/// <summary>Chroma fingerprints and mix chroma, from a file.</summary>
public static class Chroma
{
    public const int Bins = ChromaExtractor.Bins;

    /// <summary>Raised whenever the fingerprint's method changes, so stored ones are made again.</summary>
    public const int Version = 1;

    /// <summary>Full-rate frames a second: 22,050 Hz with a hop of 2048.</summary>
    public const double FrameRate = (double)ConstantQ.Rate / ConstantQ.Hop;

    /// <summary>Full-rate frames averaged into one fingerprint frame.</summary>
    public const int FramesPerFingerprintFrame = 4;

    /// <summary>Fingerprint frames a second (about 2.69).</summary>
    public const double FingerprintRate = FrameRate / FramesPerFingerprintFrame;

    /// <summary>A fingerprint value of 1 is stored as this byte. 127 keeps byte products summable in 16 bits.</summary>
    public const int Levels = 127;

    /// <summary>Decodes the file and returns its fingerprint (no model is needed).</summary>
    /// <exception cref="EmbeddingException">The file could not be decoded.</exception>
    public static async Task<ChromaFingerprint> FingerprintAsync(string path, string ffmpegPath = "ffmpeg",
        CancellationToken cancellationToken = default) =>
        Fingerprint(await ReadAsync(path, ffmpegPath, cancellationToken));

    /// <summary>Decodes the mix and returns its full-rate chroma.</summary>
    /// <exception cref="EmbeddingException">The file could not be decoded.</exception>
    public static async Task<MixChroma> ReadMixAsync(string path, string ffmpegPath = "ffmpeg",
        CancellationToken cancellationToken = default) =>
        new(await ReadAsync(path, ffmpegPath, cancellationToken));

    private static async Task<float[]> ReadAsync(string path, string ffmpegPath, CancellationToken cancellationToken)
    {
        var extractor = new ChromaExtractor();
        var converter = new SourceConverter(null, extractor);
        await AudioDecoder.DecodeAsync(ffmpegPath, path, converter, AudioDecoder.CreateBuffer(), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return extractor.Complete();
    }

    /// <summary>Every 4 full-rate frames averaged, scaled to length 1 and stored as bytes.</summary>
    public static ChromaFingerprint Fingerprint(ReadOnlySpan<float> frames)
    {
        var count = frames.Length / Bins;
        var blocks = (count + FramesPerFingerprintFrame - 1) / FramesPerFingerprintFrame;
        var bytes = new byte[blocks * Bins];
        var mean = new float[Bins];
        for (var j = 0; j < blocks; j++)
        {
            Array.Clear(mean);
            var end = Math.Min(count, (j + 1) * FramesPerFingerprintFrame);
            for (var k = j * FramesPerFingerprintFrame; k < end; k++)
                for (var c = 0; c < Bins; c++) mean[c] += frames[k * Bins + c];
            ChromaExtractor.Normalise(mean);
            Quantise(mean, bytes.AsSpan(j * Bins, Bins));
        }
        return new ChromaFingerprint(bytes, Version);
    }

    /// <summary>Scales a frame to length 1; leaves a silent frame at 0.</summary>
    public static void Normalise(Span<float> frame) => ChromaExtractor.Normalise(frame);

    /// <summary>Values from 0 to 1 to bytes from 0 to <see cref="Levels"/>.</summary>
    public static void Quantise(ReadOnlySpan<float> values, Span<byte> bytes)
    {
        for (var i = 0; i < values.Length; i++)
            bytes[i] = (byte)Math.Clamp((int)MathF.Round(values[i] * Levels), 0, Levels);
    }
}
