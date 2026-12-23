using Coral.Inference;

namespace Coral.Inference.Tests;

public class ChromaTests
{
    private const int Rate = 44100;

    /// <summary>Pitch classes from C (0) to B (11); A is 9.</summary>
    private const int C = 0, E = 4, G = 7, A = 9;

    private static float[] Tones(double seconds, int rate, params double[] hz)
    {
        var samples = new float[(int)(seconds * rate)];
        for (var i = 0; i < samples.Length; i++)
            foreach (var f in hz)
                samples[i] += (float)(0.3 * Math.Sin(2 * Math.PI * f * i / rate));
        return samples;
    }

    private static double Note(int midi, double cents = 0) => 440 * Math.Pow(2, (midi - 69 + cents / 100) / 12);

    /// <summary>The constant-Q frames of the samples, pushed in chunks of <paramref name="chunk"/>.</summary>
    private static float[] ConstantQ(float[] samples, int rate, int chunk = 4096)
    {
        var extractor = new ChromaExtractor();
        extractor.Start(rate);
        for (var i = 0; i < samples.Length; i += chunk)
            extractor.PushNative(samples.AsSpan(i, Math.Min(chunk, samples.Length - i)));
        return extractor.CompleteAsync().GetAwaiter().GetResult();
    }

    private static float[] MeanChroma(ChromaFingerprint fingerprint)
    {
        var mean = new float[Chroma.Bins];
        // Leave out the first and last frames: the smoothing reaches into the silence there
        for (var j = 3; j < fingerprint.FrameCount - 3; j++)
            for (var c = 0; c < Chroma.Bins; c++) mean[c] += fingerprint.Frames[j * Chroma.Bins + c];
        return mean;
    }

    private static int[] Strongest(float[] chroma, int count) =>
        Enumerable.Range(0, Chroma.Bins).OrderByDescending(c => chroma[c]).Take(count).Order().ToArray();

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(22050)]
    public void A440_GivesA(int rate)
    {
        var fingerprint = Chroma.FromConstantQ(ConstantQ(Tones(20, rate, 440), rate));
        Assert.Equal([A], Strongest(MeanChroma(fingerprint), 1));
    }

    [Fact]
    public void LowAndHighNotes_GiveTheirPitchClass()
    {
        // C2 (65 Hz) in the lowest octaves, E7 (2637 Hz) in the highest
        Assert.Equal([C], Strongest(MeanChroma(Chroma.FromConstantQ(ConstantQ(Tones(20, Rate, Note(36)), Rate))), 1));
        Assert.Equal([E], Strongest(MeanChroma(Chroma.FromConstantQ(ConstantQ(Tones(20, Rate, Note(100)), Rate))), 1));
    }

    [Fact]
    public void CMajorChord_GivesCEG()
    {
        var fingerprint = Chroma.FromConstantQ(ConstantQ(Tones(20, Rate, Note(60), Note(64), Note(67)), Rate));
        Assert.Equal([C, E, G], Strongest(MeanChroma(fingerprint), 3));
    }

    [Fact]
    public void Tuning_FindsAToneSharpOfA440_AndCorrectsIt()
    {
        // 40 cents sharp: without the tuning step, part of the energy lands on A#
        var folded = ConstantQ(Tones(20, Rate, Note(69, cents: 40), Note(76, cents: 40)), Rate);
        Assert.Equal(1.2, ChromaExtractor.Tuning(folded), 0.1); // a bin is a third of a semitone

        var tuned = MeanChroma(Chroma.FromConstantQ(folded));
        var untuned = MeanChroma(Chroma.Fingerprint(ChromaExtractor.Cens(folded, 0)));
        Assert.Equal([E, A], Strongest(tuned, 2));
        Assert.True(tuned[A + 1] < untuned[A + 1]);
    }

    [Fact]
    public void FrameRate_Is2Point69ASecond_AndFiveMinutesAreAbout10KB()
    {
        var fingerprint = Chroma.FromConstantQ(ConstantQ(Tones(300, 22050, 440, 523), 22050));
        Assert.Equal(300 * Chroma.FingerprintRate, fingerprint.FrameCount, 1.0);
        Assert.InRange(fingerprint.Frames.Length, 9500, 10000);
        Assert.Equal(2.69, Chroma.FingerprintRate, 0.01);
    }

    [Fact]
    public void ChunkSize_DoesNotChangeTheFingerprint()
    {
        var samples = Tones(30, 48000, 220, 330, 554);
        var a = Chroma.FromConstantQ(ConstantQ(samples, 48000, chunk: 1000));
        var b = Chroma.FromConstantQ(ConstantQ(samples, 48000, chunk: 77777));
        Assert.Equal(a.Frames, b.Frames);
    }

    [Fact]
    public void Silence_GivesZeroFrames()
    {
        var fingerprint = Chroma.FromConstantQ(ConstantQ(new float[Rate * 10], Rate));
        Assert.All(fingerprint.Frames, b => Assert.Equal(0, b));
    }

    [Fact]
    public void FingerprintFrames_HaveLengthOne()
    {
        var fingerprint = Chroma.FromConstantQ(ConstantQ(Tones(20, Rate, 196, 247, 294), Rate));
        for (var j = 0; j < fingerprint.FrameCount; j++)
        {
            var length = Math.Sqrt(Enumerable.Range(0, Chroma.Bins)
                .Sum(c => Math.Pow(fingerprint.Frames[j * Chroma.Bins + c] / (double)Chroma.Levels, 2)));
            Assert.Equal(1, length, 0.02);
        }
    }

    [Fact]
    public void Mix_HasEveryPitchShift_AndShiftOneSemitoneIsTheNextPitchClass()
    {
        var folded = ConstantQ(Tones(20, Rate, 440), Rate);
        var shifted = Enumerable.Range(-Chroma.MaxShift, 2 * Chroma.MaxShift + 1)
            .Select(shift => ChromaExtractor.Cens(folded, shift)).ToArray();
        var mix = new MixChroma(shifted);
        var middle = mix.FrameCount / 2 * Chroma.Bins;
        // A tone heard a semitone up (A#) reads as A once the bins are read 3 thirds higher
        Assert.Equal(A, ArgMax(mix.Frames(0).AsSpan(middle, Chroma.Bins)));
        Assert.Equal(A - 1, ArgMax(mix.Frames(3).AsSpan(middle, Chroma.Bins)));
        Assert.Equal(A + 1, ArgMax(mix.Frames(-3).AsSpan(middle, Chroma.Bins)));
    }

    [Fact]
    public async Task Pipeline_GivesTheSameFingerprintAsFingerprintAsync()
    {
        var fixture = Fixture.Load("music_stereo_44k");
        using var pipeline = new EmbeddingPipeline(new NoModel());
        var analysis = await pipeline.AnalyseAsync(fixture.AudioPath, 0);
        var alone = await Chroma.FingerprintAsync(fixture.AudioPath);

        Assert.NotNull(analysis.Fingerprint);
        Assert.Equal(Chroma.Version, analysis.Fingerprint.Version);
        Assert.Equal(alone.Frames, analysis.Fingerprint.Frames);
        Assert.Contains(alone.Frames, b => b > 0);
    }

    private static int ArgMax(ReadOnlySpan<float> values)
    {
        var best = 0;
        for (var i = 1; i < values.Length; i++)
            if (values[i] > values[best]) best = i;
        return best;
    }

    private sealed class NoModel : IEmbeddingBackend
    {
        public string Name => "None";
        public void Run(float[] patches, int count, float[] embeddings) => Array.Clear(embeddings, 0, count * EmbeddingModel.Dimensions);
        public void Dispose() { }
    }
}

public class ChromaResamplerTests
{
    [Theory]
    [InlineData(44100, 11025)]
    [InlineData(48000, 11025)]
    [InlineData(44056, 11025)] // a ratio with no small fraction: the nearest of 512 phases
    [InlineData(8000, 11025)]
    public void KeepsATone_AtTheRightTime(int inRate, int outRate)
    {
        const double hz = 1000;
        var input = Enumerable.Range(0, inRate * 2).Select(i => (float)Math.Sin(2 * Math.PI * hz * i / inRate)).ToArray();
        var output = new List<float>();
        var resampler = new ChromaResampler(inRate, outRate, 3000.0 / inRate, Math.Min(6000.0, inRate / 2.0) / inRate,
            s => output.AddRange(s.ToArray()));
        foreach (var chunk in input.Chunk(3001)) resampler.Push(chunk);
        resampler.Finish();

        Assert.Equal(Math.Ceiling(input.Length * (double)outRate / inRate), output.Count);
        // Away from the edges, output n is the tone at time n / outRate
        for (var n = outRate / 4; n < output.Count - outRate / 4; n += 97)
            Assert.Equal(Math.Sin(2 * Math.PI * hz * n / outRate), output[n], 0.01);
    }

    [Fact]
    public void RemovesWhatLiesAboveTheStopBand()
    {
        const int inRate = 44100;
        var input = Enumerable.Range(0, inRate).Select(i => (float)Math.Sin(2 * Math.PI * 9000 * i / inRate)).ToArray();
        var output = new List<float>();
        var resampler = new ChromaResampler(inRate, 11025, 4200.0 / inRate, 6800.0 / inRate, s => output.AddRange(s.ToArray()));
        resampler.Push(input);
        resampler.Finish();
        Assert.True(output.Skip(1000).Take(8000).Max(Math.Abs) < 0.001);
    }
}
