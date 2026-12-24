using Coral.Inference.GpuRuntime;
using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference.Tests;

/// <summary>
/// The models on this machine's GPU provider against the CPU: CoreML on a Mac (in the package Coral ships), CUDA with
/// CORAL_GPU_DATA set to a data folder whose gpu-runtime folder has Coral's downloaded GPU files. Skipped without the
/// models (CORAL_EMBEDDING_MODEL, CORAL_MOOD_MODELS) or without a GPU provider.
/// With CORAL_GPU_DATA, run it alone (dotnet test --filter GpuProviderTests): the GPU build of ONNX Runtime must load
/// before anything else in the process uses ONNX Runtime.
/// </summary>
public class GpuProviderTests
{
    [SkippableFact]
    public void Models_GiveTheCpusResults_OnTheGpu()
    {
        var model = TestModel.Path();
        var moods = Environment.GetEnvironmentVariable("CORAL_MOOD_MODELS");
        Skip.If(string.IsNullOrEmpty(moods) || !File.Exists(Path.Combine(moods, MoodModel.BackboneFileName)),
            $"Set CORAL_MOOD_MODELS to a folder with {MoodModel.BackboneFileName} and the mood heads.");
        var data = Environment.GetEnvironmentVariable("CORAL_GPU_DATA");
        if (!string.IsNullOrEmpty(data)) OnnxRuntimeLoader.Install(data);

        var backbone = Path.Combine(moods!, MoodModel.BackboneFileName);
        using var gpu = OnnxSessions.Choose(false, new OrtProviderSource(), s => ProviderCheck.Run(s,
            [new(model, s.Provider.BatchSize), new(backbone, MoodModel.PatchesPerTrack)]));
        Skip.If(gpu.FallbackReason == "this build of ONNX Runtime has no GPU provider", gpu.FallbackReason);
        Skip.If(gpu.FallbackReason?.Contains(OrtProviderSource.NoMetalGpu) == true, gpu.FallbackReason);
        Assert.Null(gpu.FallbackReason);
        using var cpu = OnnxSessions.Cpu(false);

        foreach (var name in Fixture.Names)
        {
            var fixture = Fixture.Load(name);
            if (fixture.MelFrames.Length < PatchFrames) continue;

            // EffNet, a whole batch and a short last one (padded on the GPU).
            using (var onGpu = new OnnxEmbeddingBackend(model, gpu))
            using (var onCpu = new OnnxEmbeddingBackend(model, cpu))
            {
                var available = (fixture.MelFrames.Length - PatchFrames) / PatchHop + 1;
                foreach (var count in new[] { Math.Min(available, onGpu.BatchSize), Math.Min(available, 3) })
                {
                    var patches = Patches(fixture, count, onGpu.BatchSize);
                    var expected = new float[onGpu.BatchSize * Dimensions];
                    var actual = new float[onGpu.BatchSize * Dimensions];
                    onCpu.Run(patches, count, expected);
                    onGpu.Run(patches, count, actual);
                    for (var p = 0; p < count; p++)
                    {
                        var cosine = Vectors.Cosine(expected.AsSpan(p * Dimensions, Dimensions), actual.AsSpan(p * Dimensions, Dimensions));
                        Assert.True(cosine >= ProviderCheck.MinCosine, $"{name}, {count} patches, patch {p}: cosine {cosine}");
                    }
                }
            }

            // MusiCNN and the heads.
            using var moodGpu = new OnnxMoodBackend(moods!, gpu, valenceEnergy: File.Exists(Path.Combine(moods!, MoodModel.DeamFileName)));
            using var moodCpu = new OnnxMoodBackend(moods!, cpu, valenceEnergy: moodGpu.HasValenceEnergy);
            var a = Classify(moodCpu, fixture);
            var b = Classify(moodGpu, fixture);
            Assert.NotNull(a);
            Assert.Equal(a.Mood.Aggressive, b!.Mood.Aggressive, 3);
            Assert.Equal(a.Mood.Relaxed, b.Mood.Relaxed, 3);
            Assert.Equal(a.Mood.Happy, b.Mood.Happy, 3);
            if (a.ValenceEnergy != null)
            {
                Assert.Equal(a.ValenceEnergy.Valence, b.ValenceEnergy!.Valence, 2);
                Assert.Equal(a.ValenceEnergy.Energy, b.ValenceEnergy.Energy, 2);
            }
        }
    }

    /// <summary>The first <paramref name="count"/> EffNet patches of the clip, in a buffer of <paramref name="rows"/>.</summary>
    private static float[] Patches(Fixture fixture, int count, int rows)
    {
        var patches = new float[rows * PatchSize];
        for (var p = 0; p < count; p++)
        for (var f = 0; f < PatchFrames; f++)
            fixture.MelFrames[p * PatchHop + f].CopyTo(patches, p * PatchSize + f * Bands);
        return patches;
    }

    private static MoodResult? Classify(IMoodBackend backend, Fixture fixture)
    {
        var classifier = new MoodClassifier(backend);
        classifier.Reset(fixture.MelFrames.Length);
        for (var frame = 0; frame < fixture.MelFrames.Length; frame++)
            classifier.PushFrame(frame, fixture.MelFrames[frame]);
        return classifier.Complete();
    }
}
