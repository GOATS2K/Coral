using System.Text;

namespace Coral.Inference.Tests;

/// <summary>The tempo estimator on drum patterns made in the test, whose tempos are known.</summary>
public class BpmEstimatorTests
{
    private const int SampleRate = EmbeddingModel.SampleRate;

    [Theory]
    [InlineData(95, 95)]
    [InlineData(124, 124)]
    [InlineData(128, 128)]
    [InlineData(174, 174)]
    [InlineData(172.5, 172.5)]
    // Outside 90 to 180, the tempo is folded in, as DJ software shows it.
    [InlineData(70, 140)]
    [InlineData(200, 100)]
    public void DrumPattern_GivesItsTempo(double bpm, double expected)
    {
        var estimate = Estimate(Drums(bpm, seconds: 60));

        Assert.NotNull(estimate);
        Assert.True(Math.Abs(estimate.Bpm - expected) <= 0.5, $"{bpm} BPM: got {estimate.Bpm}");
    }

    [Fact]
    public void DrumAndBassTwoStep_OffersTheFasterTempo()
    {
        // The kicks 1.5 beats apart are the strongest pulse, so the estimate is 2/3 of 175.
        var estimate = BpmEstimator.Estimate(TwoStep(175, seconds: 60));

        Assert.NotNull(estimate);
        Assert.Equal(116.7, estimate.Bpm, 0.5);
        Assert.NotNull(estimate.Faster);
        Assert.Equal(175, estimate.Faster.Value, 0.5);
    }

    [Fact]
    public void AStraightBeat_OffersNoFasterTempo() => Assert.Null(Estimate(Drums(124, seconds: 60))!.Faster);

    [Fact]
    public void Silence_HasNoTempo() => Assert.Null(Estimate(new float[SampleRate * 30]));

    [Fact]
    public void SteadyTone_HasNoTempo()
    {
        var tone = Enumerable.Range(0, SampleRate * 30)
            .Select(i => (float)(0.3 * Math.Sin(2 * Math.PI * 440 * i / SampleRate)))
            .ToArray();

        Assert.Null(Estimate(tone));
    }

    [Fact]
    public void TooShort_HasNoTempo() => Assert.Null(Estimate(Drums(124, seconds: 5)));

    [Fact]
    public void Reset_StartsANewTrack()
    {
        var estimator = new BpmEstimator();
        Push(estimator, Drums(174, seconds: 30));
        estimator.Complete();
        estimator.Reset();
        Push(estimator, Drums(124, seconds: 30));

        Assert.Equal(124, estimator.Complete()!.Bpm, 0.5);
    }

    [Fact]
    public async Task Pipeline_GivesTheTempo_FromTheFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"coral-drums-{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(path, Wav(Drums(124, seconds: 40)));
        try
        {
            using var pipeline = new EmbeddingPipeline(new NoModel());
            var analysis = await pipeline.AnalyseAsync(path, 40);

            Assert.NotNull(analysis.Bpm);
            Assert.Equal(124, analysis.Bpm.Bpm, 0.5);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static BpmEstimate? Estimate(float[] audio)
    {
        var estimator = new BpmEstimator();
        Push(estimator, audio);
        return estimator.Complete();
    }

    /// <summary>The real path: audio → the embedder's mel frames → the estimator.</summary>
    private static void Push(BpmEstimator estimator, float[] audio)
    {
        var embedder = new TrackEmbedder(new NoModel(), melSink: estimator);
        embedder.PushMono(audio);
        if (audio.Length >= SampleRate * 3) embedder.Complete();
    }

    /// <summary>A kick on every beat, a hat between beats and a quiet pad, at 16 kHz.</summary>
    private static float[] Drums(double bpm, double seconds)
    {
        var audio = new float[(int)(seconds * SampleRate)];
        var random = new Random(1);
        var beat = 60.0 / bpm * SampleRate;
        for (var i = 0; i < audio.Length; i++)
            audio[i] = (float)(0.05 * Math.Sin(2 * Math.PI * 220 * i / SampleRate));

        for (var start = 0.0; start < audio.Length; start += beat)
        {
            var kick = (int)start;
            for (var j = 0; j < SampleRate / 8 && kick + j < audio.Length; j++)
                audio[kick + j] += (float)(0.8 * Math.Exp(-j / 800.0) * Math.Sin(2 * Math.PI * 60 * j / SampleRate));

            var hat = (int)(start + beat / 2);
            for (var j = 0; j < SampleRate / 40 && hat + j < audio.Length; j++)
                audio[hat + j] += (float)(0.2 * Math.Exp(-j / 100.0) * (random.NextDouble() * 2 - 1));
        }

        return audio;
    }

    /// <summary>
    /// The onset envelope of a drum and bass two-step at <see cref="BpmEstimator.FrameRate"/>: per bar a kick on 1 and
    /// on the "and" of 3, quieter snares on 2 and 4 and hats on the eighths. The kicks are 1.5 beats apart.
    /// </summary>
    private static float[] TwoStep(double bpm, double seconds)
    {
        var envelope = new float[(int)(seconds * BpmEstimator.FrameRate)];
        var beat = 60 * BpmEstimator.FrameRate / bpm;
        for (var bar = 0.0; bar < envelope.Length; bar += 4 * beat)
        {
            Hit(envelope, bar, 1);
            Hit(envelope, bar + 2.5 * beat, 1);
            Hit(envelope, bar + beat, 0.4f);
            Hit(envelope, bar + 3 * beat, 0.4f);
            for (var eighth = 0; eighth < 8; eighth++) Hit(envelope, bar + eighth * beat / 2, 0.4f);
        }

        return envelope;
    }

    private static void Hit(float[] envelope, double at, float strength)
    {
        var frame = (int)Math.Round(at);
        if (frame < envelope.Length) envelope[frame] += strength;
    }

    /// <summary>16 kHz mono 32-bit float WAV.</summary>
    private static byte[] Wav(float[] samples)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + samples.Length * 4);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)3); // IEEE float
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 4);
        writer.Write((short)4);
        writer.Write((short)32);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(samples.Length * 4);
        foreach (var sample in samples) writer.Write(sample);
        writer.Flush();
        return stream.ToArray();
    }

    private sealed class NoModel : IEmbeddingBackend
    {
        public string Name => "None";
        public void Run(float[] patches, int count, float[] embeddings) => Array.Clear(embeddings, 0, count * EmbeddingModel.Dimensions);
        public void Dispose() { }
    }
}

public class LibraryTempoTests
{
    private static readonly double[] None = [];

    [Fact]
    public void NoTags_KeepsTheEstimate() => Assert.Equal(87, LibraryTempo.Choose(87, None, None));

    [Fact]
    public void AlbumTags_PickTheirReading() =>
        Assert.Equal(174, LibraryTempo.Choose(87, [174, 172, 175], [87, 88]));

    [Fact]
    public void FewAlbumTags_UseTheGenre() =>
        Assert.Equal(184, LibraryTempo.Choose(92, [92], [184, 186, 190, 92]));

    [Fact]
    public void TagsNearNoReading_KeepTheEstimate() =>
        Assert.Equal(124, LibraryTempo.Choose(124, [140, 141, 142], None));

    [Fact]
    public void AnEqualCount_KeepsTheEstimate() =>
        Assert.Equal(120, LibraryTempo.Choose(120, [120, 240, 60], None));

    [Fact]
    public void TheFasterTempo_WinsWhenMoreTagsAgree() =>
        Assert.Equal(175, LibraryTempo.Choose(116.7, None, [175, 174, 176, 172, 116], faster: 175));

    [Fact]
    public void TheFasterTempo_IsReadLikeTheEstimate() =>
        Assert.Equal(128, LibraryTempo.Choose(170.7, [128, 127, 128], None, faster: 256));

    [Fact]
    public void TheFasterTempo_LosesWhenFewerTagsAgree() =>
        Assert.Equal(98, LibraryTempo.Choose(98, [98, 99, 97, 147], None, faster: 147));

    [Fact]
    public void TheFasterTempo_LosesATie() =>
        Assert.Equal(98, LibraryTempo.Choose(98, [98, 147, 100], None, faster: 147));

    [Theory]
    [InlineData("Drum & Bass", 175)]
    [InlineData("Liquid DnB", 175)]
    [InlineData("Trip Hop", 116.7)]
    [InlineData(null, 116.7)]
    public void WithoutTags_DrumAndBassGetsItsUsualTempo(string? genre, double expected) =>
        Assert.Equal(expected, LibraryTempo.Choose(116.7, None, LibraryTempo.UsualTempos(genre), faster: 175));

    [Fact]
    public void TheFasterTempo_IsNotUsedWithoutTags() =>
        Assert.Equal(116.7, LibraryTempo.Choose(116.7, None, None, faster: 175));
}
