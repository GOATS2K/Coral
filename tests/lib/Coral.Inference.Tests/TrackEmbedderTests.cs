using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference.Tests;

/// <summary>Framing, mel and patching against Essentia, without the model.</summary>
public class TrackEmbedderTests
{
    [Theory]
    [MemberData(nameof(Fixture.All), MemberType = typeof(Fixture))]
    public void MelFrames_MatchEssentia(string name)
    {
        var fixture = Fixture.Load(name);
        var backend = new RecordingBackend();
        var embedder = new TrackEmbedder(backend, EssentiaPatchHop);

        embedder.PushMono(fixture.Pcm);
        embedder.Complete();

        Assert.Equal(fixture.MelFrames.Length, embedder.Frames);
        Assert.Equal(fixture.Embeddings.Length, backend.Patches.Count);

        // Every patch is 128 consecutive frames starting at 62·p: compare each frame with Essentia's.
        var worst = 0.0;
        for (var p = 0; p < backend.Patches.Count; p++)
        for (var f = 0; f < PatchFrames; f++)
        {
            var expected = fixture.MelFrames[p * EssentiaPatchHop + f];
            for (var b = 0; b < Bands; b++)
                worst = Math.Max(worst, Math.Abs(backend.Patches[p][f * Bands + b] - expected[b]));
        }

        Assert.True(worst < 1e-4, $"largest difference from Essentia's mel frames: {worst:E2}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(37)]
    [InlineData(4096)]
    [InlineData(100_000)]
    public void ChunkSize_DoesNotChangeTheResult(int chunk)
    {
        var fixture = Fixture.Load("music_stereo_44k");
        var whole = Patches(e => e.PushMono(fixture.Pcm));

        var chunked = Patches(e =>
        {
            for (var i = 0; i < fixture.Pcm.Length; i += chunk)
                e.PushMono(fixture.Pcm.AsSpan(i, Math.Min(chunk, fixture.Pcm.Length - i)));
        });

        Assert.Equal(whole.Count, chunked.Count);
        for (var p = 0; p < whole.Count; p++) Assert.Equal(whole[p], chunked[p]);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(128)]
    public void BackendBatchSize_SetsThePatchesPerCall_SamePatches(int batchSize)
    {
        var fixture = Fixture.Load("music_stereo_44k");
        var standard = new RecordingBackend();
        var standardEmbedder = new TrackEmbedder(standard, EssentiaPatchHop);
        standardEmbedder.PushMono(fixture.Pcm);
        standardEmbedder.Complete();
        var batched = new RecordingBackend(batchSize: batchSize);
        var embedder = new TrackEmbedder(batched, EssentiaPatchHop);
        embedder.PushMono(fixture.Pcm);
        embedder.Complete();

        Assert.All(batched.Calls, count => Assert.InRange(count, 1, batchSize));
        Assert.Equal((standard.Patches.Count + batchSize - 1) / batchSize, batched.Calls.Count);
        Assert.Equal(standard.Patches, batched.Patches);
    }

    [Fact]
    public void Reuse_GivesTheSameResultAsAFreshInstance()
    {
        var first = Fixture.Load("music_stereo_44k");
        var second = Fixture.Load("tone_mono_48k");
        var backend = new RecordingBackend();
        var embedder = new TrackEmbedder(backend);

        embedder.PushMono(first.Pcm);
        embedder.Complete();
        var afterFirst = backend.Patches.Count;
        embedder.Reset();
        embedder.PushMono(second.Pcm);
        embedder.Complete();

        var reused = backend.Patches.Skip(afterFirst).ToList();
        var fresh = Patches(e => e.PushMono(second.Pcm), PatchHop);
        Assert.Equal(fresh.Count, reused.Count);
        for (var p = 0; p < fresh.Count; p++) Assert.Equal(fresh[p], reused[p]);
    }

    [Fact]
    public void PatchHop_TakesEverySecondEssentiaPatch()
    {
        var fixture = Fixture.Load("music_stereo_44k");
        var essentia = Patches(e => e.PushMono(fixture.Pcm), EssentiaPatchHop);
        var coral = Patches(e => e.PushMono(fixture.Pcm), PatchHop);

        Assert.Equal((essentia.Count + 1) / 2, coral.Count);
        for (var p = 0; p < coral.Count; p++) Assert.Equal(essentia[2 * p], coral[p]);
    }

    [Fact]
    public void TooShortForOnePatch_Throws()
    {
        var embedder = new TrackEmbedder(new RecordingBackend());
        embedder.PushMono(new float[SampleRate]); // 1 second

        Assert.Throws<EmbeddingException>(() => embedder.Complete());
    }

    [Fact]
    public void Silence_GivesFiniteFrames()
    {
        var backend = new RecordingBackend();
        var embedder = new TrackEmbedder(backend);
        embedder.PushMono(new float[SampleRate * 5]);
        embedder.Complete();

        Assert.NotEmpty(backend.Patches);
        Assert.All(backend.Patches, patch => Assert.All(patch, v => Assert.Equal(0f, v)));
    }

    private static List<float[]> Patches(Action<TrackEmbedder> push, int patchHop = EssentiaPatchHop)
    {
        var backend = new RecordingBackend();
        var embedder = new TrackEmbedder(backend, patchHop);
        push(embedder);
        embedder.Complete();
        return backend.Patches;
    }
}
