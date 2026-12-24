using System.Collections.Concurrent;

namespace Coral.Inference;

/// <summary>What one pass over a track gives: its embedding, key, mood, tempo and chroma fingerprint.</summary>
/// <param name="Key">Null when the track has no pitch to read.</param>
/// <param name="Mood">Null without the mood models, or when the track's length was not given.</param>
/// <param name="Bpm">Null when the track has no pulse. Folded into 90 to 180 BPM (see <see cref="LibraryTempo"/>).</param>
/// <param name="ValenceEnergy">Null without the DEAM head, or when there is no mood.</param>
/// <param name="Fingerprint">The chroma fingerprint that finds the track in a mix (<see cref="Chroma"/>).</param>
public sealed record TrackAnalysis(float[] Embedding, KeyEstimate? Key, Mood? Mood, BpmEstimate? Bpm = null,
    ValenceEnergy? ValenceEnergy = null, ChromaFingerprint? Fingerprint = null);

/// <summary>
/// Computes a track's embedding, key, mood, tempo and chroma fingerprint in one decode: ffmpeg → Essentia-identical mono
/// 16 kHz conversion → mel frames → patches → model → mean (and the key estimator on the same 16 kHz samples, the mood
/// model on some of the same mel frames, the tempo estimator on all of them, and the chroma on the mono audio at its
/// own rate), streamed so memory grows with track length only by the chroma's 36 bins a frame (1.4 MB for 15 min).
/// Safe to call concurrently; the caller limits concurrency (EmbeddingWorker's MaxConcurrentInstances), and the pool
/// keeps one worker state (about 2 MB) per concurrent call.
/// </summary>
public sealed class EmbeddingPipeline : IDisposable
{
    private readonly IEmbeddingBackend _backend;
    private readonly IMoodBackend? _moodBackend;
    private readonly string _ffmpegPath;
    private readonly ConcurrentBag<Worker> _workers = new();

    /// <param name="moodBackend">The mood models, or null to skip mood.</param>
    /// <param name="ffmpegPath">The ffmpeg executable ("ffmpeg" to use the PATH).</param>
    public EmbeddingPipeline(IEmbeddingBackend backend, IMoodBackend? moodBackend = null, string ffmpegPath = "ffmpeg")
    {
        _backend = backend;
        _moodBackend = moodBackend;
        _ffmpegPath = ffmpegPath;
    }

    /// <summary>Execution provider the model runs on, for logs.</summary>
    public string BackendName => _backend.Name;

    /// <summary>Whether <see cref="AnalyseAsync"/> gives a mood.</summary>
    public bool HasMood => _moodBackend != null;

    /// <summary>Whether <see cref="AnalyseAsync"/> gives valence and energy.</summary>
    public bool HasValenceEnergy => _moodBackend?.HasValenceEnergy == true;

    /// <summary>Returns the track's <see cref="EmbeddingModel.Dimensions"/>-float mean embedding.</summary>
    /// <exception cref="EmbeddingException">The file could not be decoded or is too short.</exception>
    public async Task<float[]> EmbedAsync(string path, CancellationToken cancellationToken = default) =>
        (await AnalyseAsync(path, 0, cancellationToken)).Embedding;

    /// <summary>Returns the track's embedding, key, mood and tempo.</summary>
    /// <param name="durationSeconds">The track's length, to spread the mood patches over it (0: no mood).</param>
    /// <exception cref="EmbeddingException">The file could not be decoded or is too short.</exception>
    public async Task<TrackAnalysis> AnalyseAsync(string path, double durationSeconds,
        CancellationToken cancellationToken = default)
    {
        var worker = _workers.TryTake(out var pooled) ? pooled : CreateWorker();
        try
        {
            worker.Embedder.Reset();
            worker.Key.Reset();
            worker.Bpm.Reset();
            worker.Mood?.Reset(ExpectedFrames(durationSeconds));
            worker.Chroma.Reset();
            worker.Converter.Reset();
            await AudioDecoder.DecodeAsync(_ffmpegPath, path, worker.Converter, worker.Buffer, cancellationToken);
            // Each step takes up to a second on a slow computer: a stop needn't wait for all of them.
            cancellationToken.ThrowIfCancellationRequested();
            var embedding = worker.Embedder.Complete();
            cancellationToken.ThrowIfCancellationRequested();
            var mood = worker.Mood?.Complete();
            cancellationToken.ThrowIfCancellationRequested();
            var key = worker.Key.Complete();
            cancellationToken.ThrowIfCancellationRequested();
            var fingerprint = Chroma.FromConstantQ(await worker.Chroma.CompleteAsync());
            return new TrackAnalysis(embedding, key, mood?.Mood, worker.Bpm.Complete(), mood?.ValenceEnergy, fingerprint);
        }
        finally
        {
            worker.Chroma.Abandon();
            _workers.Add(worker);
        }
    }

    public void Dispose()
    {
        _backend.Dispose();
        _moodBackend?.Dispose();
    }

    /// <summary>Mel frames in a track this long (see <see cref="TrackEmbedder"/>'s framing).</summary>
    internal static long ExpectedFrames(double durationSeconds) => durationSeconds <= 0
        ? 0
        : 1 + (long)Math.Ceiling(durationSeconds * EmbeddingModel.SampleRate / EmbeddingModel.FrameHop);

    private Worker CreateWorker()
    {
        var mood = _moodBackend == null ? null : new MoodClassifier(_moodBackend);
        var bpm = new BpmEstimator();
        var embedder = new TrackEmbedder(_backend, melSink: new MelTee(bpm, mood));
        var key = new KeyEstimator();
        var chroma = new ChromaExtractor();
        var converter = new SourceConverter(new MonoTee(embedder, key), chroma);
        return new Worker(embedder, key, mood, bpm, chroma, converter, AudioDecoder.CreateBuffer());
    }

    private sealed record Worker(
        TrackEmbedder Embedder, KeyEstimator Key, MoodClassifier? Mood, BpmEstimator Bpm, ChromaExtractor Chroma,
        SourceConverter Converter,
        byte[] Buffer);

    /// <summary>Sends each mel frame to the tempo estimator and, when there is one, the mood model.</summary>
    private sealed class MelTee(BpmEstimator bpm, MoodClassifier? mood) : IMelSink
    {
        public void PushFrame(int frame, ReadOnlySpan<float> bands)
        {
            bpm.PushFrame(frame, bands);
            mood?.PushFrame(frame, bands);
        }
    }

    /// <summary>Sends the 16 kHz samples to the embedder and the key estimator.</summary>
    private sealed class MonoTee(TrackEmbedder embedder, KeyEstimator key) : IMonoSink
    {
        public void PushMono(ReadOnlySpan<float> samples)
        {
            embedder.PushMono(samples);
            key.PushMono(samples);
        }
    }
}
