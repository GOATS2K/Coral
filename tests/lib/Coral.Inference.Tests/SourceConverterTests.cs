using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference.Tests;

/// <summary>Decoding and the mono 16 kHz conversion against Essentia's MonoLoader(resampleQuality=4).</summary>
public class SourceConverterTests
{
    [Theory]
    [MemberData(nameof(Fixture.All), MemberType = typeof(Fixture))]
    public async Task DecodedAudio_MatchesEssentia(string name)
    {
        var fixture = Fixture.Load(name);
        var sink = new RecordingSink();
        var converter = new SourceConverter(sink);
        converter.Reset();

        await AudioDecoder.DecodeAsync("ffmpeg", fixture.AudioPath, converter, AudioDecoder.CreateBuffer(), CancellationToken.None);

        Assert.Equal(fixture.Pcm.Length, sink.Samples.Count);
        var worst = fixture.Pcm.Select((expected, i) => Math.Abs(expected - sink.Samples[i])).Max();
        Assert.True(worst <= 1e-6, $"largest difference from Essentia's audio: {worst:E2}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(4096)]
    [InlineData(50_000)]
    public void ChunkSize_DoesNotChangeTheResult(int framesPerChunk)
    {
        var stereo = Noise(44100 * 3 * 2, seed: 1);
        var whole = Convert(2, 44100, c => c.Push(stereo));

        var chunked = Convert(2, 44100, c =>
        {
            for (var i = 0; i < stereo.Length; i += framesPerChunk * 2)
                c.Push(stereo.AsSpan(i, Math.Min(framesPerChunk * 2, stereo.Length - i)));
        });

        Assert.Equal(whole, chunked);
    }

    [Fact]
    public void Stereo_IsMixedDownAsTheMeanOfBothChannels()
    {
        var left = Noise(48000, seed: 2);
        var right = Noise(48000, seed: 3);
        var stereo = new float[left.Length * 2];
        var mono = new float[left.Length];
        for (var i = 0; i < left.Length; i++)
        {
            stereo[2 * i] = left[i];
            stereo[2 * i + 1] = right[i];
            mono[i] = (left[i] + right[i]) * 0.5f;
        }

        Assert.Equal(Convert(1, 48000, c => c.Push(mono)), Convert(2, 48000, c => c.Push(stereo)));
    }

    [Fact]
    public void At16kHz_PassesTheSignalThrough()
    {
        var mono = Noise(SampleRate * 2, seed: 4);
        Assert.Equal(mono, Convert(1, SampleRate, c => c.Push(mono)));
    }

    [Fact]
    public void Finish_WithoutAnyAudio_Throws()
    {
        var converter = new SourceConverter(new RecordingSink());
        converter.Reset();
        Assert.Throws<EmbeddingException>(() => converter.Finish());
    }

    [Fact]
    public void WavFormat_ParsesFfmpegsPipeHeader_AndWaitsForAnIncompleteOne()
    {
        // What ffmpeg writes for stereo 48 kHz float to a pipe: fmt (18 bytes), LIST, then data of unknown size.
        var header = System.Convert.FromHexString(
            "52494646FFFFFFFF57415645666D74201200000003000200" +
            "80BB000000DC05000800200000004C4953541A000000494E" +
            "464F495346540D0000004C61766636312E372E3130300000" +
            "64617461FFFFFFFF");

        var format = WavFormat.TryParse(header, out var dataOffset);

        Assert.Equal(new WavFormat(2, 48000), format);
        Assert.Equal(header.Length, dataOffset);
        Assert.Null(WavFormat.TryParse(header.AsSpan(0, header.Length - 4), out _));
        Assert.Null(WavFormat.TryParse(header.AsSpan(0, 30), out _));
    }

    private static float[] Convert(int channels, int sampleRate, Action<SourceConverter> push)
    {
        var sink = new RecordingSink();
        var converter = new SourceConverter(sink);
        converter.Reset();
        converter.Start(channels, sampleRate);
        push(converter);
        converter.Finish();
        return sink.Samples.ToArray();
    }

    private static float[] Noise(int count, int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, count).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray();
    }

    private sealed class RecordingSink : IMonoSink
    {
        public List<float> Samples { get; } = [];
        public void PushMono(ReadOnlySpan<float> samples) => Samples.AddRange(samples);
    }
}
