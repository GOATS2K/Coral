using Coral.Inference;

namespace Coral.Services.Mixes;

/// <summary>A stored fingerprint and its track.</summary>
public sealed record StoredFingerprint(Guid TrackId, byte[] Frames);

/// <summary>
/// Every track's fingerprint in memory for a mix search, and a rough copy with every
/// <see cref="CoarseFrames"/> frames averaged. Both padded with zeros so a query vector may read past a track's end.
/// </summary>
public sealed class FingerprintIndex
{
    /// <summary>Fingerprint frames averaged into one frame of the rough pass.</summary>
    public const int CoarseFrames = 5;

    private const int Bins = Chroma.Bins;

    public IReadOnlyList<Guid> Ids { get; }
    internal byte[][] Frames { get; }
    internal int[] FrameCounts { get; }
    internal byte[][] Coarse { get; }
    internal int[] CoarseCounts { get; }

    public int Count => Ids.Count;

    private FingerprintIndex(Guid[] ids, byte[][] frames, int[] frameCounts, byte[][] coarse, int[] coarseCounts)
    {
        Ids = ids;
        Frames = frames;
        FrameCounts = frameCounts;
        Coarse = coarse;
        CoarseCounts = coarseCounts;
    }

    public static FingerprintIndex Build(IReadOnlyList<StoredFingerprint> fingerprints)
    {
        var ids = new Guid[fingerprints.Count];
        var frames = new byte[fingerprints.Count][];
        var counts = new int[fingerprints.Count];
        var coarse = new byte[fingerprints.Count][];
        var coarseCounts = new int[fingerprints.Count];
        var mean = new float[Bins];
        for (var t = 0; t < fingerprints.Count; t++)
        {
            var source = fingerprints[t].Frames;
            ids[t] = fingerprints[t].TrackId;
            counts[t] = source.Length / Bins;
            frames[t] = new byte[counts[t] * Bins + ByteDot.Width];
            source.AsSpan(0, counts[t] * Bins).CopyTo(frames[t]);

            coarseCounts[t] = counts[t] / CoarseFrames;
            coarse[t] = new byte[coarseCounts[t] * Bins + ByteDot.Width];
            for (var j = 0; j < coarseCounts[t]; j++)
            {
                Array.Clear(mean);
                for (var k = j * CoarseFrames; k < (j + 1) * CoarseFrames; k++)
                    for (var c = 0; c < Bins; c++) mean[c] += source[k * Bins + c];
                Chroma.Normalise(mean);
                Chroma.Quantise(mean, coarse[t].AsSpan(j * Bins, Bins));
            }
        }
        return new FingerprintIndex(ids, frames, counts, coarse, coarseCounts);
    }
}
