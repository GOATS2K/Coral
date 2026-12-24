using System.Numerics;
using System.Runtime.InteropServices;

namespace Coral.Inference;

/// <summary>
/// Changes the sample rate of a mono stream with a windowed-sinc low-pass (Hamming window, about 53 dB down), pushed
/// in chunks of any size. Output sample n is the filter centred on input position n · inRate / outRate, so the output
/// is not delayed. Before the start and after the end the input is taken as silence.
/// <para>
/// Only the band the chroma reads must be clean: <c>pass</c> is the highest frequency kept as it is, <c>stop</c> the
/// lowest that is removed, both in cycles per input sample. Aliases of what lies between land above the pass band.
/// </para>
/// <list type="bullet">
/// <item>A whole-number ratio (44.1 kHz to 11,025 Hz, each octave of the constant-Q transform) is computed 256 outputs
/// at a time: the input is split into its <c>ratio</c> phases, so each tap is one vector multiply-add over 8
/// outputs in a row.</item>
/// <item>Another ratio with a denominator up to 512 (48 kHz is 640/147) uses each output's exact filter phase, else the
/// nearest of 512 phases.</item>
/// </list>
/// </summary>
internal sealed class ChromaResampler
{
    private const int MaxPhases = 512;
    private const int Block = 256;

    private readonly Action<ReadOnlySpan<float>> _sink;
    private readonly long _num;      // input samples per output sample = _num / _den
    private readonly long _den;
    private readonly bool _exact;
    private readonly double _step;
    private readonly int _half;      // taps on each side of the centre
    private readonly float[][] _taps; // per phase: 2 · _half + 1 taps, from centre − _half
    private readonly float[] _output = new float[Block];
    private int _outputCount;

    // Whole-number ratios: the input split into its phases, and the taps of each phase
    private readonly int _ratio;
    private readonly float[][] _phaseTaps = [];
    private readonly float[][] _phases = [];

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

        // Hamming: a transition about 3.3 / taps of the input rate wide. What leaks through lies 53 dB down, far
        // under the chroma's smallest step (5 % of a frame's energy).
        var cutoff = (pass + stop) / 2;
        var taps = (int)Math.Ceiling(3.3 / (stop - pass));
        _half = Math.Max(1, taps / 2);
        var width = _half + 1.0;
        _taps = new float[phases][];
        for (var p = 0; p < phases; p++)
        {
            var fraction = (double)p / phases; // the centre lies this far after the middle tap's input
            var row = new double[2 * _half + 1];
            double sum = 0;
            for (var m = 0; m < row.Length; m++)
            {
                var x = m - _half - fraction;  // input index − centre
                var sinc = x == 0 ? 1 : Math.Sin(2 * Math.PI * cutoff * x) / (2 * Math.PI * cutoff * x);
                var u = (x + width) / (2 * width);
                var window = u is <= 0 or >= 1 ? 0 : 0.54 - 0.46 * Math.Cos(2 * Math.PI * u);
                row[m] = sinc * window;
                sum += row[m];
            }
            _taps[p] = row.Select(v => (float)(v / sum)).ToArray(); // a gain of 1 at 0 Hz
        }

        if (_den == 1)
        {
            // Tap m = j · ratio + r reads phase r's sample j after the output's own
            _ratio = (int)_num;
            var perPhase = (_taps[0].Length + _ratio - 1) / _ratio;
            _phaseTaps = Enumerable.Range(0, _ratio)
                .Select(r => Enumerable.Range(0, perPhase)
                    .Select(j => j * _ratio + r < _taps[0].Length ? _taps[0][j * _ratio + r] : 0f).ToArray())
                .ToArray();
            _phases = Enumerable.Range(0, _ratio).Select(_ => new float[Block + perPhase]).ToArray();
        }

        // Silence before the start, so the first outputs' taps have samples on both sides
        _bufferStart = -_half;
        _bufferCount = _half;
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
            Emit(long.MaxValue);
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
            Emit(total);
        }
        Flush();
    }

    /// <summary>Emits every output up to <paramref name="limit"/> whose taps are all in the buffer.</summary>
    private void Emit(long limit)
    {
        var available = _bufferStart + _bufferCount;
        if (_ratio > 0)
        {
            EmitBlocks(available, limit);
            return;
        }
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
            if (centre + _half >= available) break;
            var taps = _taps[phase];
            _output[_outputCount++] = VectorMath.Dot(_buffer.AsSpan((int)(centre - _half - _bufferStart), taps.Length), taps);
            if (_outputCount == _output.Length) Flush();
            _next++;
        }
    }

    /// <summary>A whole-number ratio, a block of outputs at a time.</summary>
    private void EmitBlocks(long available, long limit)
    {
        var perPhase = _phaseTaps[0].Length;
        while (_next < limit)
        {
            // Outputs whose last tap (centre + _half) is in the buffer
            var ready = (long)Math.Floor((available - 1 - _half) / (double)_ratio) + 1;
            var count = (int)Math.Min(Block, Math.Min(limit, ready) - _next);
            if (count <= 0) break;
            Flush();

            // Phase r, sample k: the input at the first output's tap 0, plus k · ratio + r
            var first = (int)(_next * _ratio - _half - _bufferStart);
            var length = count - 1 + perPhase;
            for (var r = 0; r < _ratio; r++)
            {
                var phase = _phases[r];
                for (var k = 0; k < length; k++)
                {
                    var index = first + k * _ratio + r;
                    phase[k] = index < _bufferCount ? _buffer[index] : 0f; // past the end: only taps of weight 0
                }
            }

            var output = _output.AsSpan(0, count);
            output.Clear();
            for (var r = 0; r < _ratio; r++)
            {
                var phase = _phases[r];
                var taps = _phaseTaps[r];
                for (var j = 0; j < perPhase; j++)
                    VectorMath.AddScaled(phase.AsSpan(j, count), taps[j], output);
            }
            _outputCount = count;
            _next += count;
        }
    }

    /// <summary>Drops the inputs no output needs any more, and makes room.</summary>
    private void Compact()
    {
        var keepFrom = Math.Max(_bufferStart, (long)Math.Floor(_next * _step) - _half - 1);
        var drop = (int)Math.Min(keepFrom - _bufferStart, _bufferCount); // the next frame may start past the end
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

/// <summary>Two dot products of one span (<see cref="VectorMath.Dot2"/>). A struct: it is made for every constant-Q bin.</summary>
internal readonly record struct DotPair(float B, float C);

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

    /// <summary>The dot products of <paramref name="a"/> with <paramref name="b"/> and with <paramref name="c"/>, reading <paramref name="a"/> once.</summary>
    public static DotPair Dot2(ReadOnlySpan<float> a, ReadOnlySpan<float> b, ReadOnlySpan<float> c)
    {
        var va = MemoryMarshal.Cast<float, Vector<float>>(a);
        var vb = MemoryMarshal.Cast<float, Vector<float>>(b[..a.Length]);
        var vc = MemoryMarshal.Cast<float, Vector<float>>(c[..a.Length]);
        var accB = Vector<float>.Zero;
        var accC = Vector<float>.Zero;
        for (var i = 0; i < va.Length; i++)
        {
            accB += va[i] * vb[i];
            accC += va[i] * vc[i];
        }
        float sumB = Vector.Sum(accB), sumC = Vector.Sum(accC);
        for (var i = va.Length * Vector<float>.Count; i < a.Length; i++)
        {
            sumB += a[i] * b[i];
            sumC += a[i] * c[i];
        }
        return new DotPair(sumB, sumC);
    }

    /// <summary><paramref name="target"/> += <paramref name="scale"/> · <paramref name="source"/>.</summary>
    public static void AddScaled(ReadOnlySpan<float> source, float scale, Span<float> target)
    {
        var vs = MemoryMarshal.Cast<float, Vector<float>>(source[..target.Length]);
        var vt = MemoryMarshal.Cast<float, Vector<float>>(target);
        var factor = new Vector<float>(scale);
        for (var i = 0; i < vt.Length; i++) vt[i] += factor * vs[i];
        for (var i = vt.Length * Vector<float>.Count; i < target.Length; i++) target[i] += scale * source[i];
    }
}
