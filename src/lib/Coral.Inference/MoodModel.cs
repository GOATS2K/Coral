namespace Coral.Inference;

/// <summary>A track's mood: each score is a probability from 0 to 1.</summary>
public sealed record Mood(float Aggressive, float Relaxed, float Happy);

/// <summary>
/// Essentia's MusiCNN (trained on the Million Song Dataset) and its mood heads, as Essentia publishes them in ONNX.
/// MusiCNN takes the same mel frames as the embedding model (<see cref="MelFrontend"/>), in patches of 187 frames
/// (3 s). Each head takes MusiCNN's 200-dim embedding of a patch and returns two class probabilities.
/// </summary>
public static class MoodModel
{
    public const string BackboneFileName = "msd-musicnn-1.onnx";
    public const string AggressiveFileName = "mood_aggressive-msd-musicnn-1.onnx";
    public const string RelaxedFileName = "mood_relaxed-msd-musicnn-1.onnx";
    public const string HappyFileName = "mood_happy-msd-musicnn-1.onnx";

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
}

/// <summary>Runs MusiCNN and the mood heads. Implementations must be thread-safe.</summary>
public interface IMoodBackend : IDisposable
{
    /// <param name="patches"><paramref name="count"/> patches, each [<see cref="MoodModel.PatchFrames"/>, <see cref="EmbeddingModel.Bands"/>].</param>
    /// <param name="moods">Receives <paramref name="count"/> × 3 scores: aggressive, relaxed, happy.</param>
    void Run(float[] patches, int count, float[] moods);
}
