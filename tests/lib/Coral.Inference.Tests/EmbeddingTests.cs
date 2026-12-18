using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference.Tests;

/// <summary>The model and the whole pipeline against Essentia. Needs Coral's model file (see <see cref="TestModel"/>).</summary>
public class EmbeddingTests
{
    [SkippableTheory]
    [MemberData(nameof(Fixture.All), MemberType = typeof(Fixture))]
    public void Embeddings_MatchEssentia_OnEssentiasAudio(string name)
    {
        var fixture = Fixture.Load(name);
        using var backend = new RecordingBackend(new OnnxEmbeddingBackend(TestModel.Path(), memoryArena: false));
        var embedder = new TrackEmbedder(backend, EssentiaPatchHop);

        embedder.PushMono(fixture.Pcm);
        var mean = embedder.Complete();

        Assert.Equal(fixture.Embeddings.Length, backend.Embeddings.Count);
        var worstPatch = fixture.Embeddings.Select((expected, p) => Vectors.Cosine(backend.Embeddings[p], expected)).Min();
        var pooled = Vectors.Cosine(mean, fixture.MeanEmbedding());
        Assert.True(worstPatch >= 0.9999, $"worst patch cosine {worstPatch:F6}");
        Assert.True(pooled >= 0.99999, $"mean cosine {pooled:F7}");
    }

    [SkippableTheory]
    [MemberData(nameof(Fixture.All), MemberType = typeof(Fixture))]
    public async Task Pipeline_MatchesEssentia_FromTheFile(string name)
    {
        var fixture = Fixture.Load(name);
        using var pipeline = new EmbeddingPipeline(new OnnxEmbeddingBackend(TestModel.Path(), memoryArena: false));

        var embedding = await pipeline.EmbedAsync(fixture.AudioPath);

        // Same audio as Essentia's (see SourceConverterTests); Coral averages every second of Essentia's patches.
        var cosine = Vectors.Cosine(embedding, fixture.MeanEmbedding(step: PatchHop / EssentiaPatchHop));
        Assert.True(cosine >= 0.99999, $"cosine to Essentia {cosine:F7}");
    }

    [SkippableFact]
    public async Task Pipeline_ConcurrentCalls_GiveTheSameResultAsSequentialOnes()
    {
        using var pipeline = new EmbeddingPipeline(new OnnxEmbeddingBackend(TestModel.Path(), memoryArena: false));
        var paths = Fixture.Names.Select(n => Fixture.Load(n).AudioPath).ToArray();

        var sequential = new List<float[]>();
        foreach (var path in paths) sequential.Add(await pipeline.EmbedAsync(path));
        var concurrent = await Task.WhenAll(paths.Concat(paths).Select(p => pipeline.EmbedAsync(p)));

        for (var i = 0; i < concurrent.Length; i++)
            Assert.Equal(sequential[i % paths.Length], concurrent[i]);
    }

    [SkippableFact]
    public async Task Pipeline_UndecodableFile_ThrowsEmbeddingException()
    {
        using var pipeline = new EmbeddingPipeline(new OnnxEmbeddingBackend(TestModel.Path(), memoryArena: false));
        var path = Path.Combine(Path.GetTempPath(), $"coral-not-audio-{Guid.NewGuid():N}.flac");
        await File.WriteAllBytesAsync(path, new byte[4096]);
        try
        {
            await Assert.ThrowsAsync<EmbeddingException>(() => pipeline.EmbedAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
