using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference;

/// <summary>
/// Port of Essentia's TensorflowInputMusiCNN, the model's input features: a symmetric Hann window, power
/// spectrum, 96 Slaney-mel triangular bands over 0–8 kHz (linear weighting, normalised by triangle area,
/// Essentia's "unit_tri"), then log10(1 + 10000·x). Read from Essentia's source; any change here must still pass
/// the comparison against Essentia's own frames in Coral.Inference.Tests.
/// </summary>
internal sealed class MelFrontend
{
    private const int Bins = FrameSize / 2 + 1;

    private static readonly float[] Window = Enumerable.Range(0, FrameSize)
        .Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FrameSize - 1))))
        .ToArray();

    private static readonly MelFilter[] Filters = CreateFilters();
    private static readonly Fft Fft = new(FrameSize);

    private readonly double[] _re = new double[FrameSize];
    private readonly double[] _im = new double[FrameSize];
    private readonly double[] _power = new double[Bins];

    private sealed record MelFilter(int FirstBin, float[] Weights);

    /// <summary>Computes one mel frame from 512 samples (zero-padded by the caller where they overhang the signal).</summary>
    public void ComputeFrame(ReadOnlySpan<float> samples, Span<float> bands)
    {
        for (var i = 0; i < FrameSize; i++)
        {
            _re[i] = samples[i] * Window[i];
            _im[i] = 0.0;
        }

        // Essentia windows with zero phase (rotates the frame); that does not change the magnitude spectrum.
        Fft.Transform(_re, _im);
        for (var k = 0; k < Bins; k++)
            _power[k] = _re[k] * _re[k] + _im[k] * _im[k];

        for (var b = 0; b < Bands; b++)
        {
            var filter = Filters[b];
            var sum = 0.0;
            for (var j = 0; j < filter.Weights.Length; j++)
                sum += _power[filter.FirstBin + j] * filter.Weights[j];
            bands[b] = (float)Math.Log10(1.0 + 10000.0 * sum);
        }
    }

    /// <summary>Slaney's mel scale (Auditory Toolbox): linear below 1 kHz, logarithmic above.</summary>
    private static double HzToMel(double hz) =>
        hz < 1000 ? hz * 3 / 200.0 : 15.0 + Math.Log(hz / 1000.0) / (Math.Log(6.4) / 27.0);

    private static double MelToHz(double mel) =>
        mel < 15 ? mel / (3 / 200.0) : 1000.0 * Math.Exp(Math.Log(6.4) / 27.0 * (mel - 15.0));

    private static MelFilter[] CreateFilters()
    {
        var low = HzToMel(0);
        var step = (HzToMel(SampleRate / 2.0) - low) / (Bands + 1);
        var edges = Enumerable.Range(0, Bands + 2).Select(i => MelToHz(low + i * step)).ToArray();
        var binHz = SampleRate / 2.0 / (Bins - 1);

        var filters = new MelFilter[Bands];
        for (var b = 0; b < Bands; b++)
        {
            double left = edges[b], centre = edges[b + 1], right = edges[b + 2];
            var first = (int)Math.Ceiling(left / binHz);
            var last = (int)Math.Floor(right / binHz);
            var area = (right - left) / 2.0;
            var weights = new float[last - first + 1];
            for (var j = first; j <= last; j++)
            {
                var hz = j * binHz;
                var rising = hz < centre;
                var weight = rising ? (hz - left) / (centre - left) : (right - hz) / (right - centre);
                weights[j - first] = (float)(weight / area);
            }

            filters[b] = new MelFilter(first, weights);
        }

        return filters;
    }
}

/// <summary>Iterative radix-2 complex FFT for one power-of-two size, with precomputed twiddles.</summary>
internal sealed class Fft
{
    private readonly int _size;
    private readonly int[] _bitReverse;
    private readonly double[] _cos;
    private readonly double[] _sin;

    public Fft(int size)
    {
        _size = size;
        var bits = (int)Math.Log2(size);
        _bitReverse = Enumerable.Range(0, size).Select(i => ReverseBits(i, bits)).ToArray();
        _cos = Enumerable.Range(0, size / 2).Select(k => Math.Cos(-2 * Math.PI * k / size)).ToArray();
        _sin = Enumerable.Range(0, size / 2).Select(k => Math.Sin(-2 * Math.PI * k / size)).ToArray();
    }

    public void Transform(double[] re, double[] im)
    {
        for (var i = 0; i < _size; i++)
        {
            var j = _bitReverse[i];
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }

        for (var length = 2; length <= _size; length <<= 1)
        {
            var half = length / 2;
            var stride = _size / length;
            for (var start = 0; start < _size; start += length)
            for (var k = 0; k < half; k++)
            {
                var wr = _cos[k * stride];
                var wi = _sin[k * stride];
                var a = start + k;
                var b = a + half;
                var tr = re[b] * wr - im[b] * wi;
                var ti = re[b] * wi + im[b] * wr;
                re[b] = re[a] - tr;
                im[b] = im[a] - ti;
                re[a] += tr;
                im[a] += ti;
            }
        }
    }

    private static int ReverseBits(int value, int bits)
    {
        var reversed = 0;
        for (var b = 0; b < bits; b++)
            reversed |= ((value >> b) & 1) << (bits - 1 - b);
        return reversed;
    }
}
