using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference;

/// <summary>
/// Turns one track's 16 kHz mono audio, pushed in chunks of any size, into its mean embedding. Owns all its buffers
/// (about 1 MB) and reuses them across tracks, so memory does not grow with track length. Not thread-safe: one
/// track at a time per instance.
/// </summary>
/// <remarks>
/// Framing follows Essentia's streaming FrameCutter as used by TensorflowPredictEffnetDiscogs: the first frame is
/// centred on sample 0 (half of it zeros), and frames continue, zero-padded, up to and including the first frame
/// whose centre reaches the end of the signal: 1 + ceil(n / 256) frames. (The padding estimate in
/// TensorflowPredictEffnetDiscogs::padSignal says 1 + ceil((n − 256) / 256); the cutter itself emits one more.)
/// Patches are 128 frames; a trailing partial patch is dropped, as Essentia does.
/// </remarks>
internal sealed class TrackEmbedder : IMonoSink
{
    private const int BlockSamples = 8192;

    private readonly IEmbeddingBackend _backend;
    private readonly IMelSink? _melSink;
    private readonly int _patchHop;
    private readonly MelFrontend _mel = new();
    private readonly float[] _samples = new float[BlockSamples + 2 * FrameSize]; // samples not yet framed
    private readonly float[] _ring = new float[PatchSize];                      // last 128 frames; slot = frame % 128
    private readonly int _batchSize;
    private readonly float[] _batch;
    private readonly float[] _output;
    private readonly double[] _sum = new double[Dimensions];

    private int _count;
    private int _cursor;
    private int _frames;
    private int _inBatch;
    private int _patches;
    private long _totalSamples;

    /// <param name="patchHop">Frames between patch starts: <see cref="EmbeddingModel.PatchHop"/>, or Essentia's 62 in tests.</param>
    /// <param name="melSink">Also receives every mel frame (the mood model reads the same frames).</param>
    public TrackEmbedder(IEmbeddingBackend backend, int patchHop = PatchHop, IMelSink? melSink = null)
    {
        _backend = backend;
        _melSink = melSink;
        _patchHop = patchHop;
        _batchSize = backend.BatchSize;
        _batch = new float[_batchSize * PatchSize];
        _output = new float[_batchSize * Dimensions];
        Reset();
    }

    /// <summary>Patches that went through the model for the current track.</summary>
    public int Patches => _patches;

    /// <summary>Mel frames computed for the current track.</summary>
    public int Frames => _frames;

    /// <summary>Starts a new track.</summary>
    public void Reset()
    {
        Array.Clear(_samples, 0, FrameSize / 2);
        _count = FrameSize / 2;
        _cursor = 0;
        _frames = 0;
        _inBatch = 0;
        _patches = 0;
        _totalSamples = 0;
        Array.Clear(_sum);
    }

    /// <summary>Adds 16 kHz mono samples (see <see cref="SourceConverter"/>).</summary>
    public void PushMono(ReadOnlySpan<float> samples)
    {
        while (!samples.IsEmpty)
        {
            var take = Math.Min(BlockSamples, samples.Length);
            samples[..take].CopyTo(_samples.AsSpan(_count, take));
            Append(take);
            samples = samples[take..];
        }
    }

    /// <summary>Ends the track and returns its mean embedding.</summary>
    /// <exception cref="EmbeddingException">The track is shorter than one patch (about 2 seconds).</exception>
    public float[] Complete()
    {
        var totalFrames = 1 + (int)((_totalSamples + FrameHop - 1) / FrameHop);
        Array.Clear(_samples, _count, FrameSize);
        _count += FrameSize;
        EmitFrames(totalFrames);
        if (_inBatch > 0) RunBatch();

        if (_patches == 0)
            throw new EmbeddingException("The track is too short to analyse: it needs about 2 seconds of audio.");

        var mean = new float[Dimensions];
        for (var i = 0; i < Dimensions; i++)
            mean[i] = (float)(_sum[i] / _patches);
        return mean;
    }

    private void Append(int samples)
    {
        _count += samples;
        _totalSamples += samples;
        EmitFrames(int.MaxValue);
    }

    private void EmitFrames(int frameLimit)
    {
        while (_frames < frameLimit && _cursor + FrameSize <= _count)
        {
            var slot = _frames % PatchFrames;
            _mel.ComputeFrame(_samples.AsSpan(_cursor, FrameSize), _ring.AsSpan(slot * Bands, Bands));
            _melSink?.PushFrame(_frames, _ring.AsSpan(slot * Bands, Bands));
            _cursor += FrameHop;
            OnFrame(_frames++);
        }

        // Keep only the samples the next frame still needs.
        var keep = _count - _cursor;
        _samples.AsSpan(_cursor, keep).CopyTo(_samples);
        _count = keep;
        _cursor = 0;
    }

    private void OnFrame(int frame)
    {
        var first = frame - (PatchFrames - 1);
        if (first < 0 || first % _patchHop != 0) return;

        // Copy frames first..frame out of the ring, oldest first, into the next batch slot.
        var destination = _batch.AsSpan(_inBatch * PatchSize, PatchSize);
        var start = first % PatchFrames * Bands;
        var tail = PatchSize - start;
        _ring.AsSpan(start, tail).CopyTo(destination);
        _ring.AsSpan(0, start).CopyTo(destination[tail..]);

        if (++_inBatch == _batchSize) RunBatch();
    }

    private void RunBatch()
    {
        _backend.Run(_batch, _inBatch, _output);
        for (var p = 0; p < _inBatch; p++)
        {
            var embedding = _output.AsSpan(p * Dimensions, Dimensions);
            for (var i = 0; i < Dimensions; i++)
                _sum[i] += embedding[i];
        }

        _patches += _inBatch;
        _inBatch = 0;
    }
}
