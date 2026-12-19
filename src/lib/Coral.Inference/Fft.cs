using System.Numerics;
using System.Runtime.InteropServices;

namespace Coral.Inference;

/// <summary>
/// Iterative radix-2 complex FFT for one power-of-two size, with precomputed twiddles. The stages whose butterflies
/// span at least one vector run several butterflies at once with <see cref="Vector{T}"/>; each lane does the same
/// float operations, in the same order, as the scalar butterfly, so the result is the same bit for bit.
/// </summary>
internal sealed class Fft
{
    private readonly int _size;
    private readonly int[] _bitReverse;
    private readonly float[] _cos;
    private readonly float[] _sin;

    // Twiddles of each stage laid out in butterfly order (k = 0..half-1), so the vector stages read them in a row.
    // Same float values as _cos[k * stride] and _sin[k * stride].
    private readonly float[][] _stageCos;
    private readonly float[][] _stageSin;

    public Fft(int size)
    {
        _size = size;
        var bits = (int)Math.Log2(size);
        _bitReverse = Enumerable.Range(0, size).Select(i => ReverseBits(i, bits)).ToArray();
        _cos = Enumerable.Range(0, size / 2).Select(k => (float)Math.Cos(-2 * Math.PI * k / size)).ToArray();
        _sin = Enumerable.Range(0, size / 2).Select(k => (float)Math.Sin(-2 * Math.PI * k / size)).ToArray();
        _stageCos = new float[bits + 1][];
        _stageSin = new float[bits + 1][];
        for (var stage = 1; stage <= bits; stage++)
        {
            var half = 1 << (stage - 1);
            var stride = size >> stage;
            _stageCos[stage] = Enumerable.Range(0, half).Select(k => _cos[k * stride]).ToArray();
            _stageSin[stage] = Enumerable.Range(0, half).Select(k => _sin[k * stride]).ToArray();
        }
    }

    public void Transform(float[] re, float[] im)
    {
        if (re.Length < _size || im.Length < _size)
            throw new ArgumentException($"The FFT needs {_size} values in each array.");

        for (var i = 0; i < _size; i++)
        {
            var j = _bitReverse[i];
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }

        var stage = 1;
        for (var length = 2; length <= _size; length <<= 1, stage++)
        {
            var half = length / 2;
            if (half >= Vector<float>.Count)
                VectorStage(re, im, length, _stageCos[stage], _stageSin[stage]);
            else
                ScalarStage(re, im, length);
        }
    }

    private void ScalarStage(float[] re, float[] im, int length)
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

    private void VectorStage(float[] re, float[] im, int length, float[] cos, float[] sin)
    {
        var half = length / 2;
        var width = Vector<float>.Count;
        ref var r = ref MemoryMarshal.GetArrayDataReference(re);
        ref var m = ref MemoryMarshal.GetArrayDataReference(im);
        ref var c = ref MemoryMarshal.GetArrayDataReference(cos);
        ref var s = ref MemoryMarshal.GetArrayDataReference(sin);
        for (var start = 0; start < _size; start += length)
        for (var k = 0; k < half; k += width)
        {
            var wr = Vector.LoadUnsafe(ref c, (nuint)k);
            var wi = Vector.LoadUnsafe(ref s, (nuint)k);
            var a = (nuint)(start + k);
            var b = a + (nuint)half;
            var br = Vector.LoadUnsafe(ref r, b);
            var bi = Vector.LoadUnsafe(ref m, b);
            var ar = Vector.LoadUnsafe(ref r, a);
            var ai = Vector.LoadUnsafe(ref m, a);
            var tr = br * wr - bi * wi;
            var ti = br * wi + bi * wr;
            (ar - tr).StoreUnsafe(ref r, b);
            (ai - ti).StoreUnsafe(ref m, b);
            (ar + tr).StoreUnsafe(ref r, a);
            (ai + ti).StoreUnsafe(ref m, a);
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
