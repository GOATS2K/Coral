namespace Coral.Inference;

/// <summary>The batch size a GPU runs for a number of patches: a few fixed sizes, so it prepares each only once.</summary>
internal static class GpuBatch
{
    private const int Smallest = 16;

    /// <summary>
    /// The smallest power of two from 16 that holds <paramref name="count"/> rows, at most <paramref name="largest"/>;
    /// <paramref name="count"/> itself when the buffers can't hold the padded batch.
    /// </summary>
    /// <param name="fixedSize">Always <paramref name="largest"/> (a provider with <see cref="ExecutionProvider.FixedShapes"/>).</param>
    public static int Rows(int count, int largest, int inputRows, int outputRows, bool fixedSize = false)
    {
        var rows = fixedSize ? largest : Smallest;
        while (rows < count) rows *= 2;
        rows = Math.Min(rows, largest);
        return rows >= count && rows <= inputRows && rows <= outputRows ? rows : count;
    }
}
