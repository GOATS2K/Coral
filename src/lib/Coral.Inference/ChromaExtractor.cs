using System.Buffers;
using System.Threading.Channels;

namespace Coral.Inference;

/// <summary>Receives the decoded mono audio at the source's own rate, before any resampling.</summary>
internal interface INativeSink
{
    void Start(int sampleRate);
    void PushNative(ReadOnlySpan<float> samples);
}

/// <summary>
/// Turns one track's (or mix's) audio into CENS chroma: M. Müller, F. Kurth and M. Clausen, "Audio matching via
/// chroma-based statistical features", ISMIR 2005.
/// <list type="number">
/// <item>The audio at 11,025 Hz (<see cref="ChromaResampler"/>): the highest bin is near 4.2 kHz, so this gives the
/// same frames as 22,050 Hz with a hop of 2048, 10.77 frames a second.</item>
/// <item>A constant-Q transform (<see cref="ConstantQ"/>), its 7 octaves added into 36 bins, 3 per semitone.</item>
/// <item>Tuning (tracks): the peaks of every frame's 36 bins, placed between bins by a parabola, give a histogram of how far
/// the music lies from A440 (C. Harte and M. Sandler, "Automatic chord identification using a quantised
/// chromagram", AES 2005). The bins are read that far up or down, and each semitone's 3 bins are added.</item>
/// <item>CENS: each frame scaled to sum 1, quantised by the thresholds 0.4, 0.2, 0.1 and 0.05 (a quarter each),
/// smoothed with a 21-frame Hann window and scaled to length 1.</item>
/// </list>
/// Not thread-safe: one track at a time per instance. Each track's transform runs on a thread of its own.
/// </summary>
internal sealed class ChromaExtractor : INativeSink
{
    public const int Bins = 12;
    private const int Folded = ConstantQ.BinsPerOctave;
    private const int Smoothing = 21;
    private const double HistogramStep = 0.05; // of a bin (1/36 octave)
    private const double PeakFloor = 0.25;     // peaks under this part of the frame's top bin are left out
    private const float Tiny = 1e-30f;

    private static readonly double[] QuantSteps = [0.4, 0.2, 0.1, 0.05];
    private static readonly float[] SmoothingWindow = MakeWindow();

    private ChromaRun? _run;
    private Channel<Chunk>? _queue;
    private Task? _reader;

    /// <summary>Some decoded samples, in an array rented from the pool.</summary>
    private sealed record Chunk(float[] Samples, int Count);

    public void Reset()
    {
        Abandon();
        _run = null;
    }

    /// <summary>
    /// Starts a track. Its chroma is computed on a thread of its own, so the decode (and the rest of the analysis that
    /// reads it) never waits for it.
    /// </summary>
    public void Start(int sampleRate)
    {
        Abandon();
        var run = new ChromaRun(sampleRate);
        var queue = Channel.CreateUnbounded<Chunk>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        _run = run;
        _queue = queue;
        _reader = Task.Run(async () =>
        {
            await foreach (var chunk in queue.Reader.ReadAllAsync())
            {
                try
                {
                    run.Push(chunk.Samples.AsSpan(0, chunk.Count));
                }
                finally
                {
                    ArrayPool<float>.Shared.Return(chunk.Samples);
                }
            }
        });
    }

    public void PushNative(ReadOnlySpan<float> samples)
    {
        if (_queue == null) return;
        var copy = ArrayPool<float>.Shared.Rent(samples.Length);
        samples.CopyTo(copy);
        _queue.Writer.TryWrite(new Chunk(copy, samples.Length));
    }

    /// <summary>The constant-Q frames at 10.77 a second, each its 7 octaves added into 36 bins.</summary>
    /// <exception cref="EmbeddingException">No audio was started.</exception>
    public async Task<float[]> CompleteAsync()
    {
        if (_run == null || _queue == null || _reader == null)
            throw new EmbeddingException("ffmpeg produced no audio for this file.");
        _queue.Writer.TryComplete();
        await _reader;
        var folded = _run.Complete();
        _run = null;
        _queue = null;
        _reader = null;
        return folded;
    }

    /// <summary>Ends a track cut short: its thread stops after the samples it has.</summary>
    public void Abandon()
    {
        _queue?.Writer.TryComplete();
        _queue = null;
        _reader = null;
    }

    /// <summary>One track's resampling and constant-Q transform, and its 36-bin frames.</summary>
    private sealed class ChromaRun
    {
        private readonly ChromaResampler? _resampler;
        private readonly ConstantQ _cqt;
        private float[] _folded = new float[Folded * 4096];
        private long _samples; // at 11,025 Hz

        public ChromaRun(int sampleRate)
        {
            _cqt = new ConstantQ(AddFrame);
            if (sampleRate == ConstantQ.Rate) return;
            // Keep everything up to the top bins; what lies above may alias, as long as it lands above them.
            var pass = Math.Min(ConstantQ.HighestHz(0), 0.45 * sampleRate);
            var stop = Math.Min(ConstantQ.Rate - pass, 0.5 * sampleRate);
            _resampler = new ChromaResampler(sampleRate, ConstantQ.Rate, pass / sampleRate, stop / sampleRate, ToCqt);
        }

        public void Push(ReadOnlySpan<float> samples)
        {
            if (_resampler != null) _resampler.Push(samples);
            else ToCqt(samples);
        }

        public float[] Complete()
        {
            _resampler?.Finish();
            var frames = 1 + _samples / ConstantQ.Hop;
            EnsureFrames(frames);
            _cqt.Finish(frames);
            return _folded.AsSpan(0, (int)(frames * Folded)).ToArray();
        }

        private void ToCqt(ReadOnlySpan<float> samples)
        {
            _samples += samples.Length;
            _cqt.Push(samples);
        }

        private void AddFrame(long frame, int octave, ReadOnlySpan<float> bins)
        {
            EnsureFrames(frame + 1);
            var row = _folded.AsSpan((int)(frame * Folded), Folded);
            for (var j = 0; j < Folded; j++) row[j] += bins[j];
        }

        private void EnsureFrames(long frames)
        {
            var needed = frames * Folded;
            if (needed <= _folded.Length) return;
            var size = _folded.Length;
            while (size < needed) size *= 2;
            Array.Resize(ref _folded, size);
        }
    }

    /// <summary>
    /// From the 36-bin frames to CENS frames, 12 values each, every frame of length 1 (or 0 in silence). The 36 bins
    /// are read <paramref name="shift"/> bins higher (a third of a semitone each): the tuning, or a pitch change.
    /// </summary>
    public static float[] Cens(ReadOnlySpan<float> folded, double shift)
    {
        var frames = folded.Length / Folded;
        var tuning = shift;
        var quantised = new float[frames * Bins];
        var shifted = new float[Folded];
        for (var k = 0; k < frames; k++)
        {
            var row = folded.Slice(k * Folded, Folded);
            for (var i = 0; i < Folded; i++)
            {
                var position = i + tuning;
                var low = (int)Math.Floor(position);
                var fraction = (float)(position - low);
                shifted[i] = (1 - fraction) * row[Wrap(low)] + fraction * row[Wrap(low + 1)];
            }
            var chroma = quantised.AsSpan(k * Bins, Bins);
            for (var c = 0; c < Bins; c++)
                chroma[c] = shifted[Wrap(3 * c - 1)] + shifted[3 * c] + shifted[3 * c + 1];

            float sum = 0;
            foreach (var v in chroma) sum += v;
            if (sum <= Tiny) continue;
            for (var c = 0; c < Bins; c++)
            {
                var share = chroma[c] / sum;
                float level = 0;
                foreach (var step in QuantSteps)
                    if (share > step) level += 0.25f;
                chroma[c] = level;
            }
        }

        var cens = new float[frames * Bins];
        const int half = Smoothing / 2 + 1; // the window has a zero at each end
        for (var k = 0; k < frames; k++)
        {
            var target = cens.AsSpan(k * Bins, Bins);
            for (var m = 0; m < SmoothingWindow.Length; m++)
            {
                var source = k + m - half;
                if (source < 0 || source >= frames) continue;
                var w = SmoothingWindow[m];
                var row = quantised.AsSpan(source * Bins, Bins);
                for (var c = 0; c < Bins; c++) target[c] += w * row[c];
            }
            Normalise(target);
        }
        return cens;
    }

    /// <summary>
    /// How far the music lies from A440, in bins (a third of a semitone): from −1.5 to 1.5, so up to half a semitone.
    /// </summary>
    public static double Tuning(ReadOnlySpan<float> folded)
    {
        var frames = folded.Length / Folded;
        var histogram = new double[(int)Math.Round(3 / HistogramStep)];
        for (var k = 0; k < frames; k++)
        {
            var row = folded.Slice(k * Folded, Folded);
            float top = 0;
            foreach (var v in row) top = Math.Max(top, v);
            if (top <= Tiny) continue;
            for (var i = 0; i < Folded; i++)
            {
                double a = row[Wrap(i - 1)], b = row[i], c = row[Wrap(i + 1)];
                if (!(b > a && b >= c) || b < PeakFloor * top) continue;
                var curve = a - 2 * b + c;
                var offset = curve < 0 ? 0.5 * (a - c) / curve : 0;
                var position = i + offset;
                var deviation = position - 3 * Math.Round(position / 3);
                var slot = (int)Math.Floor((deviation + 1.5) / HistogramStep);
                histogram[Math.Clamp(slot, 0, histogram.Length - 1)] += b;
            }
        }
        var best = 0;
        for (var i = 1; i < histogram.Length; i++)
            if (histogram[i] > histogram[best]) best = i;
        return histogram[best] == 0 ? 0 : -1.5 + (best + 0.5) * HistogramStep;
    }

    /// <summary>Scales to length 1; leaves a silent frame at 0.</summary>
    internal static void Normalise(Span<float> frame)
    {
        float sum = 0;
        foreach (var v in frame) sum += v * v;
        if (sum <= Tiny) return;
        var scale = 1 / MathF.Sqrt(sum);
        for (var i = 0; i < frame.Length; i++) frame[i] *= scale;
    }

    private static int Wrap(int i) => ((i % Folded) + Folded) % Folded;

    /// <summary>A symmetric Hann window of 23 points (zero at both ends), scaled to sum 1.</summary>
    private static float[] MakeWindow()
    {
        const int n = Smoothing + 2;
        var w = Enumerable.Range(0, n).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1))).ToArray();
        var sum = w.Sum();
        return w.Select(v => (float)(v / sum)).ToArray();
    }
}
