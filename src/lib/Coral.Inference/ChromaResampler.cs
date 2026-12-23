using System.Numerics;
using System.Runtime.InteropServices;

namespace Coral.Inference;

/// <summary>
/// Changes the sample rate of a mono stream with a windowed-sinc low-pass (Blackman window), pushed in chunks of any
/// size. Output sample n is the filter centred on input position n · inRate / outRate, so the output is not delayed.
/// Before the start and after the end the input is taken as silence.
/// <para>
/// Only the band the chroma reads must be clean: <paramref name="pass"/> is the highest frequency kept as it is,
/// <paramref name="stop"/> the lowest that is removed, both in cycles per input sample. Aliases of what lies between
/// land above the pass band.
/// </para>
/// When the ratio is a fraction with a denominator up to 512 (every common rate to 11,025 Hz), each output's filter
/// phase is exact; otherwise the nearest of 512 phases is used.
/// </summary>
internal sealed class ChromaResampler
{
    private const int MaxPhases = 512;

    private readonly Action<ReadOnlySpan<float>> _sink;
    private readonly long _num;      // input samples per output sample = _num / _den
    private readonly long _den;
    private readonly bool _exact;
    private readonly double _step;
    private readonly int _half;      // taps on each side of the centre
    private readonly float[][] _taps; // per phase: 2 · _half + 1 taps, from centre − _half
    private readonly float[] _output = new float[4096];
    private int _outputCount;

    private float[] _buffer = new float[16384];
    private long _bufferStart;       // input index of _buffer[0]
    private int _bufferCount;
    private long _inputCount;
    private long _next;              // next output index

    /// <param name="inRate">Input rate, in any unit shared with <paramref name="outRate"/>.</param>
    public ChromaResampler(long inRate, long outRate, double pass, double stop, Action<ReadOnlySpan<float>> sink)
    {
        _sink = sink;
        var gcd = (long)BigInteger.GreatestCommonDivisor(inRate, outRate);
        _num = inRate / gcd;
        _den = outRate / gcd;
        _exact = _den <= MaxPhases;
        _step = (double)inRate / outRate;
        var phases = _exact ? (int)_den : MaxPhases;

        // Blackman: transition width about 5.5 / taps of the input rate.
        var cutoff = (pass + stop) / 2;
        var taps = (int)Math.Ceiling(5.5 / (stop - pass));
        _half = Math.Max(1, taps / 2);
        var width = _half + 1.0;
        _taps = new float[phases][];
        for (var p = 0; p < phases; p++)
        {
            var fraction = (double)p / phases; // centre lies this far after the tap at index 0 of the window's middle
            var row = new double[2 * _half + 1];
            double sum = 0;
            for (var m = 0; m < row.Length; m++)
            {
                var x = m - _half - fraction;  // input index − centre
                var sinc = x == 0 ? 1 : Math.Sin(2 * Math.PI * cutoff * x) / (2 * Math.PI * cutoff * x);
                var u = (x + width) / (2 * width);
                var window = u is <= 0 or >= 1
                    ? 0
                    : 0.42 - 0.5 * Math.Cos(2 * Math.PI * u) + 0.08 * Math.Cos(4 * Math.PI * u);
                row[m] = sinc * window;
                sum += row[m];
            }
            _taps[p] = row.Select(v => (float)(v / sum)).ToArray(); // a gain of 1 at 0 Hz
        }
    }

    public void Push(ReadOnlySpan<float> samples)
    {
        while (samples.Length > 0)
        {
            Compact();
            var count = Math.Min(samples.Length, _buffer.Length - _bufferCount);
            samples[..count].CopyTo(_buffer.AsSpan(_bufferCount));
            _bufferCount += count;
            _inputCount += count;
            samples = samples[count..];
            Emit(_inputCount);
        }
    }

    /// <summary>Emits the rest: as many outputs as the input's length at the output rate.</summary>
    public void Finish()
    {
        var total = (long)Math.Ceiling(_inputCount / _step);
        while (_next < total)
        {
            Compact();
            var zeros = _buffer.Length - _bufferCount;
            Array.Clear(_buffer, _bufferCount, zeros);
            _bufferCount += zeros;
            Emit(_bufferStart + _bufferCount, total);
        }
        Flush();
    }

    /// <summary>Emits every output whose taps are all in the buffer (up to input index <paramref name="available"/>).</summary>
    private void Emit(long available, long limit = long.MaxValue)
    {
        while (_next < limit)
        {
            long centre;
            int phase;
            if (_exact)
            {
                var position = _next * _num;
                centre = position / _den;
                phase = (int)(position % _den);
            }
            else
            {
                var position = _next * _step;
                centre = (long)Math.Floor(position);
                phase = (int)Math.Round((position - centre) * MaxPhases);
                if (phase == MaxPhases) { centre++; phase = 0; }
            }
            var first = centre - _half;
            if (centre + _half >= available) break;
            _output[_outputCount++] = Dot(first, _taps[phase]);
            if (_outputCount == _output.Length) Flush();
            _next++;
        }
    }

    private float Dot(long first, float[] taps)
    {
        if (first >= _bufferStart)
            return VectorMath.Dot(_buffer.AsSpan((int)(first - _bufferStart), taps.Length), taps);
        // The first outputs reach before the start: those inputs are silence.
        double sum = 0;
        for (var m = 0; m < taps.Length; m++)
        {
            var index = first + m;
            if (index >= _bufferStart) sum += taps[m] * _buffer[index - _bufferStart];
        }
        return (float)sum;
    }

    /// <summary>Drops the inputs no output needs any more, and makes room.</summary>
    private void Compact()
    {
        var keepFrom = Math.Max(_bufferStart, (long)Math.Floor(_next * _step) - _half - 1);
        var drop = (int)(keepFrom - _bufferStart);
        if (drop > 0 && _bufferCount - drop < _buffer.Length / 2)
        {
            _buffer.AsSpan(drop, _bufferCount - drop).CopyTo(_buffer);
            _bufferCount -= drop;
            _bufferStart += drop;
        }
        if (_bufferCount == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
    }

    private void Flush()
    {
        if (_outputCount == 0) return;
        _sink(_output.AsSpan(0, _outputCount));
        _outputCount = 0;
    }
}

/// <summary>Float helpers with <see cref="Vector{T}"/>.</summary>
internal static class VectorMath
{
    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var va = MemoryMarshal.Cast<float, Vector<float>>(a);
        var vb = MemoryMarshal.Cast<float, Vector<float>>(b[..a.Length]);
        var acc = Vector<float>.Zero;
        for (var i = 0; i < va.Length; i++) acc += va[i] * vb[i];
        var sum = Vector.Sum(acc);
        for (var i = va.Length * Vector<float>.Count; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }
}
