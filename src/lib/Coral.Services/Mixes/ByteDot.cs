using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Coral.Services.Mixes;

/// <summary>
/// Dot products of byte vectors with values from 0 to 127 (<see cref="Coral.Inference.Chroma.Levels"/>): two
/// products add up to at most 32,258, so AVX2's byte multiply-add fits them in 16 bits.
/// </summary>
internal static class ByteDot
{
    /// <summary>Bytes in one vector: query lengths are a multiple of this.</summary>
    public const int Width = 32;

    /// <summary>Rounds a length up to a whole number of vectors.</summary>
    public static int Padded(int length) => (length + Width - 1) / Width * Width;

    /// <summary>
    /// The highest dot product of <paramref name="query"/> with <paramref name="frames"/> starting at
    /// <paramref name="stride"/> · p, for p from 0 to <paramref name="positions"/> − 1, and that p.
    /// <paramref name="frames"/> must have <see cref="Width"/> bytes after the last position's window.
    /// </summary>
    public static int Best(ReadOnlySpan<byte> frames, int stride, int positions, ReadOnlySpan<byte> query, out int best)
    {
        if (positions > 0 && (positions - 1) * stride + query.Length > frames.Length)
            throw new ArgumentException("The frames are shorter than the last position's window.");
        if (Avx2.IsSupported && query.Length == 4 * Width) return Best4(frames, stride, positions, query, out best);
        best = 0;
        var top = int.MinValue;
        for (var p = 0; p < positions; p++)
        {
            var sum = Dot(frames[(p * stride)..], query);
            if (sum <= top) continue;
            top = sum;
            best = p;
        }
        return top;
    }

    /// <summary><see cref="Best"/> for a query of 4 vectors (the rough pass), with the query held in registers.</summary>
    private static int Best4(ReadOnlySpan<byte> frames, int stride, int positions, ReadOnlySpan<byte> query, out int best)
    {
        ref var f = ref MemoryMarshal.GetReference(frames);
        ref var q = ref MemoryMarshal.GetReference(query);
        var q0 = Vector256.LoadUnsafe(ref q, 0).AsSByte();
        var q1 = Vector256.LoadUnsafe(ref q, Width).AsSByte();
        var q2 = Vector256.LoadUnsafe(ref q, 2 * Width).AsSByte();
        var q3 = Vector256.LoadUnsafe(ref q, 3 * Width).AsSByte();
        var ones = Vector256.Create((short)1);
        best = 0;
        var top = int.MinValue;
        for (var p = 0; p < positions; p++)
        {
            var at = (nuint)(p * stride);
            var a = Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(Vector256.LoadUnsafe(ref f, at), q0), ones);
            var b = Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(Vector256.LoadUnsafe(ref f, at + Width), q1), ones);
            var c = Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(Vector256.LoadUnsafe(ref f, at + 2 * Width), q2), ones);
            var d = Avx2.MultiplyAddAdjacent(Avx2.MultiplyAddAdjacent(Vector256.LoadUnsafe(ref f, at + 3 * Width), q3), ones);
            var sum = Vector256.Sum(Avx2.Add(Avx2.Add(a, b), Avx2.Add(c, d)));
            if (sum <= top) continue;
            top = sum;
            best = p;
        }
        return top;
    }

    /// <summary>The dot product of <paramref name="query"/> (a whole number of vectors) with the start of <paramref name="frames"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Dot(ReadOnlySpan<byte> frames, ReadOnlySpan<byte> query)
    {
        ref var f = ref MemoryMarshal.GetReference(frames);
        ref var q = ref MemoryMarshal.GetReference(query);
        var length = (nuint)query.Length;
        if (frames.Length < query.Length) throw new ArgumentException("The frames are shorter than the query.");
        if (Avx2.IsSupported)
        {
            var ones = Vector256.Create((short)1);
            var acc = Vector256<int>.Zero;
            for (nuint i = 0; i < length; i += Width)
            {
                var pairs = Avx2.MultiplyAddAdjacent(Vector256.LoadUnsafe(ref f, i), Vector256.LoadUnsafe(ref q, i).AsSByte());
                acc = Avx2.Add(acc, Avx2.MultiplyAddAdjacent(pairs, ones));
            }
            return Vector256.Sum(acc);
        }
        var total = Vector128<uint>.Zero;
        for (nuint i = 0; i < length; i += 16)
        {
            var (fLow, fHigh) = Vector128.Widen(Vector128.LoadUnsafe(ref f, i));
            var (qLow, qHigh) = Vector128.Widen(Vector128.LoadUnsafe(ref q, i));
            var products = fLow * qLow; // at most 127 · 127, fits in 16 bits
            var (a, b) = Vector128.Widen(products);
            products = fHigh * qHigh;
            var (c, d) = Vector128.Widen(products);
            total += a + b + c + d;
        }
        return (int)Vector128.Sum(total);
    }
}
