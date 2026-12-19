namespace Coral.Inference.Tests;

/// <summary>The key estimator on cadences made in the test (tones with harmonics at 16 kHz), whose keys are known.</summary>
public class KeyEstimatorTests
{
    private const int SampleRate = EmbeddingModel.SampleRate;

    // Pitch classes: C = 0 … B = 11.
    public static TheoryData<string, int[][], int, bool> Cadences() => new()
    {
        // i – iv – V – i
        { "A minor", [[9, 0, 4], [2, 5, 9], [4, 8, 11], [9, 0, 4]], 9, true },
        { "F# minor", [[6, 9, 1], [11, 2, 6], [1, 5, 8], [6, 9, 1]], 6, true },
        // I – IV – V – I
        { "C major", [[0, 4, 7], [5, 9, 0], [7, 11, 2], [0, 4, 7]], 0, false },
    };

    [Theory]
    [MemberData(nameof(Cadences))]
    public void Cadence_GivesItsKey(string name, int[][] chords, int tonic, bool minor)
    {
        var estimator = new KeyEstimator();
        foreach (var _ in Enumerable.Range(0, 4))
        foreach (var chord in chords)
            estimator.PushMono(Chord(chord, seconds: 1.5));

        var key = estimator.Complete();

        Assert.NotNull(key);
        Assert.True(key.Tonic == tonic && key.Minor == minor,
            $"{name}: got tonic {key.Tonic}, {(key.Minor ? "minor" : "major")}");
    }

    [Fact]
    public void ChunkSize_DoesNotChangeTheResult()
    {
        var audio = Chord([9, 0, 4], seconds: 6).Concat(Chord([4, 8, 11], seconds: 3)).ToArray();
        var whole = new KeyEstimator();
        whole.PushMono(audio);
        var chunked = new KeyEstimator();
        for (var i = 0; i < audio.Length; i += 1000)
            chunked.PushMono(audio.AsSpan(i, Math.Min(1000, audio.Length - i)));

        Assert.Equal(whole.Complete(), chunked.Complete());
    }

    [Fact]
    public void Silence_HasNoKey()
    {
        var estimator = new KeyEstimator();
        estimator.PushMono(new float[SampleRate * 5]);

        Assert.Null(estimator.Complete());
    }

    [Fact]
    public void TooShort_HasNoKey()
    {
        var estimator = new KeyEstimator();
        estimator.PushMono(Chord([9, 0, 4], seconds: 0.3));

        Assert.Null(estimator.Complete());
    }

    [Fact]
    public void Reset_StartsANewTrack()
    {
        var estimator = new KeyEstimator();
        estimator.PushMono(Chord([0, 4, 7], seconds: 5));
        estimator.Complete();
        estimator.Reset();
        estimator.PushMono(new float[SampleRate * 5]);

        Assert.Null(estimator.Complete());
    }

    [Fact]
    public void LoudestBinAboveThePeakRange_StillSetsTheFloor()
    {
        // A 7 kHz tone 100 dB over the chord: the peak search stops at 5 kHz, but the frame's loudest bin is still
        // the tone, so the chord falls under the floor (60 dB under that bin) and there is no key.
        var chord = Chord([9, 0, 4], seconds: 5);
        var withTone = chord.Select((s, i) => s * 1e-5f + (float)Math.Sin(2 * Math.PI * 7000 * i / SampleRate)).ToArray();
        var estimator = new KeyEstimator();
        estimator.PushMono(withTone);

        Assert.Null(estimator.Complete());

        estimator.Reset();
        estimator.PushMono(chord.Select(s => s * 1e-5f).ToArray());
        Assert.NotNull(estimator.Complete());
    }

    /// <summary>The notes of a chord around middle C, each with three harmonics, plus a bass note on the root.</summary>
    private static float[] Chord(int[] pitchClasses, double seconds)
    {
        var samples = new float[(int)(seconds * SampleRate)];
        var notes = pitchClasses.Select(pc => 261.63 * Math.Pow(2, pc / 12.0))
            .Append(65.41 * Math.Pow(2, pitchClasses[0] / 12.0))
            .ToArray();
        for (var i = 0; i < samples.Length; i++)
        {
            var t = (double)i / SampleRate;
            var value = 0.0;
            foreach (var f in notes)
                for (var h = 1; h <= 3; h++)
                    value += Math.Sin(2 * Math.PI * f * h * t) / h;
            samples[i] = (float)(0.05 * value);
        }

        return samples;
    }
}
