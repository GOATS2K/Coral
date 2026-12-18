using System.Runtime.InteropServices;
using System.Text.Json;
using Coral.Inference;

namespace Coral.Inference.Tests;

/// <summary>A synthetic clip and Essentia's outputs for it (see Fixtures/generate.py).</summary>
public sealed record Fixture(string Name, string AudioPath, float[] Pcm, float[][] MelFrames, float[][] Embeddings)
{
    private static readonly string FixtureDirectory = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static readonly IReadOnlyList<string> Names = ["music_stereo_44k", "tone_mono_48k", "silent_lead_stereo_22k"];

    public static TheoryData<string> All()
    {
        var data = new TheoryData<string>();
        foreach (var name in Names) data.Add(name);
        return data;
    }

    public static Fixture Load(string name)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDirectory, "manifest.json")));
        var clip = manifest.RootElement.GetProperty("clips").GetProperty(name);
        var frames = clip.GetProperty("frames").GetInt32();
        var patches = clip.GetProperty("patches").GetInt32();

        return new Fixture(
            name,
            Path.Combine(FixtureDirectory, name + ".flac"),
            ReadFloats(name + ".pcm.f32"),
            Rows(ReadFloats(name + ".mel.f32"), frames, EmbeddingModel.Bands),
            Rows(ReadFloats(name + ".emb.f32"), patches, EmbeddingModel.Dimensions));
    }

    /// <summary>Essentia's mean embedding over every <paramref name="step"/>-th of its patches.</summary>
    public float[] MeanEmbedding(int step = 1)
    {
        var rows = Embeddings.Where((_, i) => i % step == 0).ToArray();
        var mean = new float[EmbeddingModel.Dimensions];
        foreach (var row in rows)
            for (var i = 0; i < mean.Length; i++) mean[i] += row[i] / rows.Length;
        return mean;
    }

    private static float[] ReadFloats(string file) =>
        MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(Path.Combine(FixtureDirectory, file))).ToArray();

    private static float[][] Rows(float[] data, int rows, int width)
    {
        Assert.Equal(rows * width, data.Length);
        return Enumerable.Range(0, rows).Select(r => data.AsSpan(r * width, width).ToArray()).ToArray();
    }
}

public static class Vectors
{
    public static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }

        return dot / Math.Sqrt(na * nb);
    }
}

/// <summary>Where the tests find Coral's model; the tests that need it skip without it.</summary>
public static class TestModel
{
    public const string Variable = "CORAL_EMBEDDING_MODEL";

    public static string Path()
    {
        var path = Environment.GetEnvironmentVariable(Variable);
        Skip.If(string.IsNullOrEmpty(path) || !File.Exists(path),
            $"Set {Variable} to Coral's model file ({EmbeddingModel.FileName}, built by src/tools/embedding-model/build_model.py).");
        return path!;
    }
}

/// <summary>Records every patch it is given and optionally forwards to a real backend.</summary>
internal sealed class RecordingBackend(IEmbeddingBackend? inner = null, int batchSize = EmbeddingModel.BatchSize)
    : IEmbeddingBackend
{
    public List<float[]> Patches { get; } = [];
    public List<float[]> Embeddings { get; } = [];

    /// <summary>The patch count of each call.</summary>
    public List<int> Calls { get; } = [];

    public string Name => "Recording";

    public int BatchSize => batchSize;

    public void Run(float[] patches, int count, float[] embeddings)
    {
        Calls.Add(count);
        for (var p = 0; p < count; p++)
            Patches.Add(patches.AsSpan(p * EmbeddingModel.PatchSize, EmbeddingModel.PatchSize).ToArray());

        if (inner is null)
        {
            Array.Clear(embeddings, 0, count * EmbeddingModel.Dimensions);
            return;
        }

        inner.Run(patches, count, embeddings);
        for (var p = 0; p < count; p++)
            Embeddings.Add(embeddings.AsSpan(p * EmbeddingModel.Dimensions, EmbeddingModel.Dimensions).ToArray());
    }

    public void Dispose() => inner?.Dispose();
}
