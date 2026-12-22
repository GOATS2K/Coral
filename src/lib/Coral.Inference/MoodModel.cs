namespace Coral.Inference;

/// <summary>A track's mood: each score is a probability from 0 to 1.</summary>
public sealed record Mood(float Aggressive, float Relaxed, float Happy);

/// <summary>A track's valence and energy (arousal) from Essentia's DEAM head, each from about 1 to 9.</summary>
public sealed record ValenceEnergy(float Valence, float Energy);

/// <summary>What the mood step gives for a track: the mood, and valence and energy when the DEAM head is there.</summary>
public sealed record MoodResult(Mood Mood, ValenceEnergy? ValenceEnergy);

/// <summary>
/// Essentia's MusiCNN (trained on the Million Song Dataset) and its mood heads, as Essentia publishes them in ONNX.
/// MusiCNN takes the same mel frames as the embedding model (<see cref="MelFrontend"/>), in patches of 187 frames
/// (3 s). Each head takes MusiCNN's 200-dim embedding of a patch and returns two class probabilities. The DEAM head
/// (optional) takes the same embedding and returns valence and arousal, each from about 1 to 9.
/// </summary>
public static class MoodModel
{
    public const string BackboneFileName = "msd-musicnn-coral-1.onnx";
    public const string AggressiveFileName = "mood_aggressive-msd-musicnn-1.onnx";
    public const string RelaxedFileName = "mood_relaxed-msd-musicnn-1.onnx";
    public const string HappyFileName = "mood_happy-msd-musicnn-1.onnx";
    public const string DeamFileName = "deam-msd-musicnn-2.onnx";

    public const int PatchFrames = 187;
    public const int PatchSize = PatchFrames * EmbeddingModel.Bands;
    public const int EmbeddingDimensions = 200;

    /// <summary>
    /// Patches per track, spread evenly over the middle 80 % of it (as the essentia.js demo reads 15 % of a
    /// track). Twelve 3 s patches take about 0.7 s on one core; every patch of a 5-minute track would take 6 s.
    /// </summary>
    public const int PatchesPerTrack = 12;

    // Which output of each head is the mood (from the heads' .json files: aggressive and happy come first,
    // relaxed second).
    public const int AggressiveIndex = 0;
    public const int RelaxedIndex = 1;
    public const int HappyIndex = 0;

    // DEAM's outputs (from its .json): valence first, then arousal, which Coral calls energy.
    public const int ValenceIndex = 0;
    public const int EnergyIndex = 1;

    /// <summary>Scores per patch from <see cref="IMoodBackend.Run"/>: aggressive, relaxed, happy, valence, energy.</summary>
    public const int ScoresPerPatch = 5;
}

/// <summary>Runs MusiCNN, the mood heads and the DEAM head when it is there. Implementations must be thread-safe.</summary>
public interface IMoodBackend : IDisposable
{
    /// <summary>Whether <see cref="Run"/> fills valence and energy (the DEAM head is loaded).</summary>
    bool HasValenceEnergy { get; }

    /// <param name="patches"><paramref name="count"/> patches, each [<see cref="MoodModel.PatchFrames"/>, <see cref="EmbeddingModel.Bands"/>].</param>
    /// <param name="moods">
    /// Receives <paramref name="count"/> × <see cref="MoodModel.ScoresPerPatch"/> scores: aggressive, relaxed, happy,
    /// valence, energy. The last two are left as they are without <see cref="HasValenceEnergy"/>.
    /// </param>
    void Run(float[] patches, int count, float[] moods);
}
