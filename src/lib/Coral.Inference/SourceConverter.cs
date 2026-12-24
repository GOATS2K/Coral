using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference;

/// <summary>Receives 16 kHz mono samples.</summary>
internal interface IMonoSink
{
    void PushMono(ReadOnlySpan<float> samples);
}

/// <summary>
/// Turns decoded audio (native rate, mono or stereo) into the 16 kHz mono signal Coral.Essentia.Cli fed the model:
/// Essentia's MonoLoader with resampleQuality = 4, the setting Essentia's own documentation uses for this model.
/// That is (L+R)/2, then libsamplerate's SRC_LINEAR converter, reproduced here to within one float rounding step:
/// <list type="bullet">
/// <item>Essentia computes the ratio in single precision (16000f / rate), so the step is not exactly rate / 16000.</item>
/// <item>Output n is the linear interpolation at input position n·step − 1 (libsamplerate starts one sample late,
/// and repeats the first sample before the start).</item>
/// <item>The output has ceil(N · ratio) samples; past the end, the last input sample is repeated.</item>
/// <item>At 16 kHz there is no resampling (Essentia's Resample passes the signal through).</item>
/// </list>
/// Streaming and chunk-size independent: every output position is computed from its index, not accumulated.
/// </summary>
internal sealed class SourceConverter
{
    private const int BlockFrames = 8192;

    private readonly IMonoSink? _sink;
    private readonly INativeSink? _native;
    private readonly float[] _mono = new float[BlockFrames];
    private readonly float[] _output = new float[BlockFrames];

    private bool _started;
    private int _channels;
    private bool _passThrough;
    private double _ratio;
    private double _step;
    private long _inputBase;   // index of the first sample of the current block
    private long _nextOutput;  // index of the next output sample
    private int _outputCount;  // samples waiting in _output
    private float _first;      // x[0], stands in for x[-1]
    private float _previous;   // x[_inputBase - 1]

    /// <param name="sink">Gets the 16 kHz signal, or null for none.</param>
    /// <param name="native">Gets the mono signal at the source's own rate, before resampling (the chroma).</param>
    public SourceConverter(IMonoSink? sink, INativeSink? native = null)
    {
        _sink = sink;
        _native = native;
    }

    /// <summary>Forgets the previous track. <see cref="Start"/> must follow before any samples.</summary>
    public void Reset() => _started = false;

    /// <exception cref="EmbeddingException">More than two channels (the decoder folds those to stereo first).</exception>
    public void Start(int channels, int sampleRate)
    {
        if (channels is < 1 or > 2)
            throw new EmbeddingException($"Expected mono or stereo audio from the decoder, got {channels} channels.");
        if (sampleRate <= 0)
            throw new EmbeddingException($"Invalid sample rate {sampleRate}.");

        _started = true;
        _channels = channels;
        _passThrough = sampleRate == SampleRate;
        _ratio = (double)((float)SampleRate / sampleRate); // Essentia: Real (float) division
        _step = 1.0 / _ratio;
        _inputBase = 0;
        _nextOutput = 0;
        _outputCount = 0;
        _first = 0f;
        _previous = 0f;
        _native?.Start(sampleRate);
    }

    /// <summary>Adds interleaved samples in the channel count given to <see cref="Start"/>.</summary>
    public void Push(ReadOnlySpan<float> interleaved)
    {
        while (interleaved.Length >= _channels)
        {
            var frames = Math.Min(BlockFrames, interleaved.Length / _channels);
            var mono = _mono.AsSpan(0, frames);
            if (_channels == 1)
                interleaved[..frames].CopyTo(mono);
            else
                for (var i = 0; i < frames; i++)
                    mono[i] = (interleaved[2 * i] + interleaved[2 * i + 1]) * 0.5f;

            _native?.PushNative(mono);
            if (_sink != null) Resample(mono);
            interleaved = interleaved[(frames * _channels)..];
        }
    }

    /// <summary>Emits the last samples. Call once, after the last <see cref="Push"/>.</summary>
    /// <exception cref="EmbeddingException">The decoder produced no audio at all.</exception>
    public void Finish()
    {
        if (!_started) throw new EmbeddingException("ffmpeg produced no audio for this file.");
        if (_sink == null) return;

        var total = _inputBase;
        if (!_passThrough && total > 0)
        {
            // Outputs still pending need x[i + 1] at or past the end; libsamplerate repeats the last sample there.
            var outputTotal = (long)Math.Ceiling(total * _ratio);
            for (; _nextOutput < outputTotal; _nextOutput++)
                Emit(_previous);
        }

        Flush();
    }

    private void Resample(ReadOnlySpan<float> block)
    {
        if (_passThrough)
        {
            _sink!.PushMono(block);
            _inputBase += block.Length;
            return;
        }

        if (_inputBase == 0) _first = block[0];
        var end = _inputBase + block.Length; // one past the last available input index
        var step = _step;
        var inputBase = _inputBase;
        var nextOutput = _nextOutput;

        // Leading boundary samples (x[-1] or x[inputBase - 1] straddling the previous block).
        while (true)
        {
            var position = nextOutput * step - 1.0;
            var index = (long)Math.Floor(position);
            if (index >= inputBase) break;
            if (index + 1 >= end)
            {
                _nextOutput = nextOutput;
                _previous = block[^1];
                _inputBase = end;
                return;
            }

            var a = index < 0 ? _first : _previous;
            var b = block[(int)(index + 1 - inputBase)];
            var fraction = position - index;
            Emit((float)(a + fraction * ((double)b - a)));
            nextOutput++;
        }

        // Interior samples: position >= inputBase >= 0, so truncation equals Math.Floor and both taps live in block.
        var lastInteriorInput = end - 2;
        while (true)
        {
            var position = nextOutput * step - 1.0;
            var index = (long)position;
            if (index > lastInteriorInput) break;

            var local = (int)(index - inputBase);
            var a = block[local];
            var b = block[local + 1];
            var fraction = position - index;
            _output[_outputCount++] = (float)(a + fraction * ((double)b - a));
            if (_outputCount == _output.Length) Flush();
            nextOutput++;
        }

        _nextOutput = nextOutput;
        _previous = block[^1];
        _inputBase = end;
    }

    private void Emit(float sample)
    {
        _output[_outputCount++] = sample;
        if (_outputCount == _output.Length) Flush();
    }

    private void Flush()
    {
        if (_outputCount == 0) return;
        _sink!.PushMono(_output.AsSpan(0, _outputCount));
        _outputCount = 0;
    }
}
