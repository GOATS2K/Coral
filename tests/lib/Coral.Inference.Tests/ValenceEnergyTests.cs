using static Coral.Inference.MoodModel;

namespace Coral.Inference.Tests;

/// <summary>Essentia's MusiCNN, mood heads and DEAM head on a fixture clip. Skipped without the model files.</summary>
public class ValenceEnergyTests
{
    private const string Variable = "CORAL_MOOD_MODELS";

    /// <summary>The folder with MusiCNN, the mood heads and the DEAM head (essentia.upf.edu/models).</summary>
    private static string ModelDirectory()
    {
        var directory = Environment.GetEnvironmentVariable(Variable);
        Skip.If(string.IsNullOrEmpty(directory)
                || !new[] { BackboneFileName, AggressiveFileName, RelaxedFileName, HappyFileName, DeamFileName }
                    .All(f => File.Exists(Path.Combine(directory, f))),
            $"Set {Variable} to a folder with MusiCNN, the three mood heads and {DeamFileName}.");
        return directory!;
    }

    private static MoodResult? Classify(IMoodBackend backend, Fixture fixture)
    {
        var classifier = new MoodClassifier(backend);
        classifier.Reset(fixture.MelFrames.Length);
        for (var frame = 0; frame < fixture.MelFrames.Length; frame++)
            classifier.PushFrame(frame, fixture.MelFrames[frame]);
        return classifier.Complete();
    }

    [SkippableFact]
    public void DeamHead_GivesValenceAndEnergyFrom1To9()
    {
        var fixture = Fixture.Load("music_stereo_44k");
        using var backend = new OnnxMoodBackend(ModelDirectory(), memoryArena: false, valenceEnergy: true);

        var result = Classify(backend, fixture);

        Assert.NotNull(result?.ValenceEnergy);
        Assert.InRange(result.ValenceEnergy.Valence, 1f, 9f);
        Assert.InRange(result.ValenceEnergy.Energy, 1f, 9f);
    }

    [SkippableFact]
    public void WithoutDeamHead_SameMood_NoValenceEnergy()
    {
        var fixture = Fixture.Load("music_stereo_44k");
        var directory = ModelDirectory();
        using var withDeam = new OnnxMoodBackend(directory, memoryArena: false, valenceEnergy: true);
        using var withoutDeam = new OnnxMoodBackend(directory, memoryArena: false);

        var full = Classify(withDeam, fixture);
        var moodOnly = Classify(withoutDeam, fixture);

        Assert.False(withoutDeam.HasValenceEnergy);
        Assert.NotNull(moodOnly);
        Assert.Null(moodOnly.ValenceEnergy);
        Assert.Equal(full!.Mood.Aggressive, moodOnly.Mood.Aggressive, 5);
        Assert.Equal(full.Mood.Relaxed, moodOnly.Mood.Relaxed, 5);
        Assert.Equal(full.Mood.Happy, moodOnly.Mood.Happy, 5);
    }
}
