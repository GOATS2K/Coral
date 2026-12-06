using System.Collections.Concurrent;

namespace Coral.Inference;

/// <summary>
/// Computes a track's embedding: ffmpeg decode → Essentia-identical mono 16 kHz conversion → mel frames → patches →
/// model → mean, streamed so memory does not grow with track length. Safe to call concurrently; the caller limits
/// concurrency (EmbeddingWorker's MaxConcurrentInstances), and the pool keeps one worker state (about 1 MB) per
/// concurrent call.
/// </summary>
public sealed class EmbeddingPipeline : IDisposable
{
    private readonly IEmbeddingBackend _backend;
    private readonly string _ffmpegPath;
    private readonly ConcurrentBag<Worker> _workers = new();

    /// <param name="ffmpegPath">The ffmpeg executable ("ffmpeg" to use the PATH).</param>
    public EmbeddingPipeline(IEmbeddingBackend backend, string ffmpegPath = "ffmpeg")
    {
        _backend = backend;
        _ffmpegPath = ffmpegPath;
    }

    /// <summary>Execution provider the model runs on, for logs.</summary>
    public string BackendName => _backend.Name;

    /// <summary>Returns the track's <see cref="EmbeddingModel.Dimensions"/>-float mean embedding.</summary>
    /// <exception cref="EmbeddingException">The file could not be decoded or is too short.</exception>
    public async Task<float[]> EmbedAsync(string path, CancellationToken cancellationToken = default)
    {
        var worker = _workers.TryTake(out var pooled) ? pooled : CreateWorker();
        try
        {
            worker.Embedder.Reset();
            worker.Converter.Reset();
            await AudioDecoder.DecodeAsync(_ffmpegPath, path, worker.Converter, worker.Buffer, cancellationToken);
            return worker.Embedder.Complete();
        }
        finally
        {
            _workers.Add(worker);
        }
    }

    public void Dispose() => _backend.Dispose();

    private Worker CreateWorker()
    {
        var embedder = new TrackEmbedder(_backend);
        return new Worker(embedder, new SourceConverter(embedder), AudioDecoder.CreateBuffer());
    }

    private sealed record Worker(TrackEmbedder Embedder, SourceConverter Converter, byte[] Buffer);
}
