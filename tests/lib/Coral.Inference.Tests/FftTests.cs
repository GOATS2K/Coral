namespace Coral.Inference.Tests;

/// <summary>The vectorised FFT against the scalar one it replaced, and against a plain DFT.</summary>
public class FftTests
{
    // The sizes Coral uses (the mel front end's 256, the key estimator's 4096) and the edge where vectors start.
    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(256)]
    [InlineData(4096)]
    public void Transform_SameBitsAsTheScalarFft(int size)
    {
        var rng = new Random(size);
        var re = Enumerable.Range(0, size).Select(_ => (float)(rng.NextDouble() * 2 - 1)).ToArray();
        var im = Enumerable.Range(0, size).Select(_ => (float)(rng.NextDouble() * 2 - 1)).ToArray();
        var expectedRe = re.ToArray();
        var expectedIm = im.ToArray();

        new Fft(size).Transform(re, im);
        ScalarFft(expectedRe, expectedIm);

        Assert.Equal(expectedRe.Select(BitConverter.SingleToInt32Bits), re.Select(BitConverter.SingleToInt32Bits));
        Assert.Equal(expectedIm.Select(BitConverter.SingleToInt32Bits), im.Select(BitConverter.SingleToInt32Bits));
    }

    [Fact]
    public void Transform_MatchesADft()
    {
        const int size = 256;
        var re = Enumerable.Range(0, size).Select(i => (float)Math.Sin(0.3 * i) + 0.5f * (i % 7)).ToArray();
        var im = new float[size];
        var input = re.ToArray();

        new Fft(size).Transform(re, im);

        for (var k = 0; k < size; k++)
        {
            double sr = 0, si = 0;
            for (var n = 0; n < size; n++)
            {
                sr += input[n] * Math.Cos(-2 * Math.PI * k * n / size);
                si += input[n] * Math.Sin(-2 * Math.PI * k * n / size);
            }

            Assert.Equal(sr, re[k], 2);
            Assert.Equal(si, im[k], 2);
        }
    }

    [Fact]
    public void Transform_ShortArrays_Throw() =>
        Assert.Throws<ArgumentException>(() => new Fft(256).Transform(new float[128], new float[256]));

    /// <summary>The scalar radix-2 FFT Coral used before the vector stages, kept as the reference.</summary>
    private static void ScalarFft(float[] re, float[] im)
    {
        var size = re.Length;
        var bits = (int)Math.Log2(size);
        var cos = Enumerable.Range(0, size / 2).Select(k => (float)Math.Cos(-2 * Math.PI * k / size)).ToArray();
        var sin = Enumerable.Range(0, size / 2).Select(k => (float)Math.Sin(-2 * Math.PI * k / size)).ToArray();
        for (var i = 0; i < size; i++)
        {
            var j = 0;
            for (var b = 0; b < bits; b++) j |= ((i >> b) & 1) << (bits - 1 - b);
            if (j <= i) continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }

        for (var length = 2; length <= size; length <<= 1)
        {
            var half = length / 2;
            var stride = size / length;
            for (var start = 0; start < size; start += length)
            for (var k = 0; k < half; k++)
            {
                var wr = cos[k * stride];
                var wi = sin[k * stride];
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
}
