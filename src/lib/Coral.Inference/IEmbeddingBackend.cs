namespace Coral.Inference;

/// <summary>Runs the model: mel patches in, one embedding per patch out. Implementations must be thread-safe.</summary>
public interface IEmbeddingBackend : IDisposable
{
    /// <summary>Execution provider in use, for logs (for example "CPU" or "CUDA").</summary>
    string Name { get; }

    /// <summary>Patches per <see cref="Run"/> call that suit this backend: a GPU wants more than the CPU.</summary>
    int BatchSize => EmbeddingModel.BatchSize;

    /// <param name="patches"><paramref name="count"/> patches, each [<see cref="EmbeddingModel.PatchFrames"/>, <see cref="EmbeddingModel.Bands"/>].</param>
    /// <param name="count">Patches to run, at most <see cref="BatchSize"/>.</param>
    /// <param name="embeddings">Receives <paramref name="count"/> × <see cref="EmbeddingModel.Dimensions"/> floats.</param>
    void Run(float[] patches, int count, float[] embeddings);
}
