namespace Coral.Inference;

/// <summary>
/// A constant-Q transform of an 11,025 Hz mono stream: 7 octaves from C1, 36 bins per octave, one frame every 1024
/// samples (2048 at 22,050 Hz), frame k centred on sample k · 1024. Pushed in chunks of any size.
/// <para>
/// The method is J. Brown, "Calculation of a constant Q spectral transform", JASA 89(1), 1991: bin b has the centre
/// frequency f = C1 · 2^(b / 36) and a Hann window of Q · rate / f samples, with Q set so neighbouring bins' windows
/// overlap as in common chroma tools (Q = 1 / α, α = (2^(2/36) − 1) / (2^(2/36) + 1)). Each octave is computed at
/// half the rate of the one above it (11,025, 5,512.5, ... Hz), as in C. Schörkhuber and A. Klapuri, "Constant-Q
/// transform toolbox for music processing", SMC 2010, so every octave's windows have the same length in samples.
/// </para>
/// A bin's value is the magnitude of its window-weighted sum (the window scaled to sum 1), times √(window length at
/// 22,050 Hz): a sine of amplitude A gives about A · √N / 2, so lower bins weigh more, as in the chroma the
/// thresholds were tuned on.
/// </summary>
internal sealed class ConstantQ
{
    public const int Rate = 11025;
    public const int Hop = 1024;
    public const int Octaves = 7;
    public const int BinsPerOctave = 36;
    public const double MinHz = 32.703195662574829; // C1

    /// <summary>Q of each bin's window.</summary>
    public static readonly double Q = 1 / ((Math.Pow(2, 2.0 / BinsPerOctave) - 1) / (Math.Pow(2, 2.0 / BinsPerOctave) + 1));

    /// <summary>Gets frame k's 36 bins of octave o (0 is the highest octave, C7 to B7).</summary>
    public delegate void FrameSink(long frame, int octave, ReadOnlySpan<float> bins);

    private readonly OctaveStream[] _octaves = new OctaveStream[Octaves];

    public ConstantQ(FrameSink sink)
    {
        for (var o = Octaves - 1; o >= 0; o--)
            _octaves[o] = new OctaveStream(o, sink, o == Octaves - 1 ? null : _octaves[o + 1]);
    }

    /// <summary>Centre frequency of bin b (0 is C1).</summary>
    public static double Frequency(int bin) => MinHz * Math.Pow(2, (double)bin / BinsPerOctave);

    /// <summary>The highest frequency the octave's bins read (its top bin and the width of its window).</summary>
    public static double HighestHz(int octave) => Frequency(BinsPerOctave * (Octaves - octave) - 1) * (1 + 2 / Q);

    public void Push(ReadOnlySpan<float> samples) => _octaves[0].Push(samples);

    /// <summary>Computes the frames up to <paramref name="frames"/> − 1, with silence after the end.</summary>
    public void Finish(long frames) => _octaves[0].Finish(frames);

    /// <summary>Each octave's windows: the same for every track, so made once.</summary>
    private sealed record OctaveKernels(float[][] Real, float[][] Imaginary, int[] Half, float[] Scale);

    private static readonly OctaveKernels[] Kernels = Enumerable.Range(0, Octaves).Select(MakeKernels).ToArray();

    private static OctaveKernels MakeKernels(int octave)
    {
        var rate = (double)Rate / (1 << octave);
        var kernels = new OctaveKernels(new float[BinsPerOctave][], new float[BinsPerOctave][], new int[BinsPerOctave],
            new float[BinsPerOctave]);
        for (var j = 0; j < BinsPerOctave; j++)
        {
            var bin = BinsPerOctave * (Octaves - 1 - octave) + j;
            var hz = Frequency(bin);
            var length = Q * rate / hz;
            var half = (int)Math.Floor((length - 1) / 2);
            var real = new float[2 * half + 1];
            var imaginary = new float[2 * half + 1];
            double sum = 0;
            for (var n = -half; n <= half; n++) sum += 0.5 + 0.5 * Math.Cos(2 * Math.PI * n / length);
            for (var n = -half; n <= half; n++)
            {
                var w = (0.5 + 0.5 * Math.Cos(2 * Math.PI * n / length)) / sum;
                real[n + half] = (float)(w * Math.Cos(2 * Math.PI * hz * n / rate));
                imaginary[n + half] = (float)(-w * Math.Sin(2 * Math.PI * hz * n / rate));
            }
            kernels.Real[j] = real;
            kernels.Imaginary[j] = imaginary;
            kernels.Half[j] = half;
            kernels.Scale[j] = (float)Math.Sqrt(Q * 22050 / hz);
        }
        return kernels;
    }

    private sealed class OctaveStream
    {
        private readonly int _octave;
        private readonly FrameSink _sink;
        private readonly OctaveStream? _lower;
        private readonly ChromaResampler? _decimator;
        private readonly int _hop;
        private readonly int _maxHalf;
        private readonly float[][] _real;
        private readonly float[][] _imaginary;
        private readonly int[] _half;
        private readonly float[] _scale;
        private readonly float[] _bins = new float[BinsPerOctave];

        private float[] _buffer = new float[8192];
        private long _bufferStart;
        private int _bufferCount;
        private long _next;

        public OctaveStream(int octave, FrameSink sink, OctaveStream? lower)
        {
            _octave = octave;
            _sink = sink;
            _lower = lower;
            _hop = Hop >> octave;
            var rate = (double)Rate / (1 << octave);
            (_real, _imaginary, _half, _scale) = Kernels[octave];
            _maxHalf = _half.Max();
            // Silence before the start, so frame 0's windows have samples on both sides.
            _bufferStart = -_maxHalf;
            _bufferCount = _maxHalf;
            if (lower != null)
            {
                var pass = HighestHz(octave + 1) / rate;
                _decimator = new ChromaResampler(2, 1, pass, 0.5 - pass, lower.Push);
            }
        }

        public void Push(ReadOnlySpan<float> samples)
        {
            _decimator?.Push(samples);
            while (samples.Length > 0)
            {
                Compact();
                var count = Math.Min(samples.Length, _buffer.Length - _bufferCount);
                samples[..count].CopyTo(_buffer.AsSpan(_bufferCount));
                _bufferCount += count;
                samples = samples[count..];
                Compute(long.MaxValue);
            }
        }

        public void Finish(long frames)
        {
            _decimator?.Finish();
            while (_next < frames)
            {
                Compact();
                var zeros = _buffer.Length - _bufferCount;
                Array.Clear(_buffer, _bufferCount, zeros);
                _bufferCount += zeros;
                Compute(frames);
            }
            _lower?.Finish(frames);
        }

        private void Compute(long limit)
        {
            var end = _bufferStart + _bufferCount;
            while (_next < limit)
            {
                var centre = _next * _hop;
                if (centre + _maxHalf >= end) break;
                for (var j = 0; j < BinsPerOctave; j++)
                {
                    var start = (int)(centre - _half[j] - _bufferStart);
                    var window = _buffer.AsSpan(start, _real[j].Length);
                    var dots = VectorMath.Dot2(window, _real[j], _imaginary[j]);
                    _bins[j] = MathF.Sqrt(dots.B * dots.B + dots.C * dots.C) * _scale[j];
                }
                _sink(_next, _octave, _bins);
                _next++;
            }
        }

        private void Compact()
        {
            var keepFrom = _next * _hop - _maxHalf;
            var drop = (int)Math.Min(keepFrom - _bufferStart, _bufferCount); // the next frame may start past the end
            if (drop > 0 && _bufferCount - drop < _buffer.Length / 2)
            {
                _buffer.AsSpan(drop, _bufferCount - drop).CopyTo(_buffer);
                _bufferCount -= drop;
                _bufferStart += drop;
            }
            if (_bufferCount == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
        }
    }
}
