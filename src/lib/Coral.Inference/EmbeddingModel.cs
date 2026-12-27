namespace Coral.Inference;

/// <summary>
/// Fixed parameters of the Discogs-EffNet track embedding model and of the preprocessing it was trained with
/// (Essentia's TensorflowPredictEffnetDiscogs). Changing any of these changes the embeddings.
/// </summary>
public static class EmbeddingModel
{
    /// <summary>Coral's model file, built by src/tools/embedding-model/build_model.py.</summary>
    public const string FileName = "discogs-track-embeddings-effnet-coral-2.onnx";

    public const int SampleRate = 16000;
    public const int FrameSize = 512;
    public const int FrameHop = 256;
    public const int Bands = 96;
    public const int PatchFrames = 128;

    /// <summary>Essentia's patch hop. Every patch overlaps the next by half.</summary>
    public const int EssentiaPatchHop = 62;

    /// <summary>
    /// Coral's patch hop: every second Essentia patch, so no overlap. Halves the model's work; the mean
    /// embedding stays within cosine 0.9995 of the full-overlap one.
    /// </summary>
    public const int PatchHop = 2 * EssentiaPatchHop;

    /// <summary>Size of one embedding: the model's 1280-dim flatten layer (Essentia output PartitionedCall:1).</summary>
    public const int Dimensions = 1280;

    /// <summary>
    /// Patches per model call on the CPU. As fast as 16, and four calls at once need 74 MB instead of 290 MB.
    /// </summary>
    public const int BatchSize = 4;

    public const int PatchSize = PatchFrames * Bands;
}
