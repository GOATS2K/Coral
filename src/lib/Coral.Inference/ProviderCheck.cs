using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference;

/// <summary>
/// Checks a GPU provider before Coral uses it: each model runs the same input on it and on the CPU, and every
/// output row must point the same way (cosine at least <see cref="MinCosine"/>). A provider can be in the package and
/// still fail at run time (missing CUDA libraries, a driver or GPU it has no kernels for), or give wrong results.
/// </summary>
public static class ProviderCheck
{
    /// <summary>The GPU must give the CPU's outputs to within this cosine, row by row.</summary>
    public const double MinCosine = 0.9999;

    private const int Patches = 4;

    /// <summary>Null when every model runs on the provider and matches the CPU; else why not.</summary>
    public static string? Run(OnnxSessions sessions, IEnumerable<string> modelPaths)
    {
        foreach (var path in modelPaths)
        {
            using var cpu = sessions.OpenOnCpu(path);
            using var candidate = sessions.Open(path);
            var input = cpu.InputMetadata.Values.First();
            var frames = input.Dimensions[1];
            var bands = input.Dimensions[2];
            var data = Input(Patches * frames * bands);
            using var value = OrtValue.CreateTensorValueFromMemory(data, [Patches, frames, bands]);
            var expected = RunOnce(cpu, value);
            var actual = RunOnce(candidate, value);
            for (var o = 0; o < expected.Length; o++)
            {
                var cosine = MinRowCosine(expected[o], actual[o], Patches);
                if (!(cosine >= MinCosine))
                    return $"{Path.GetFileName(path)} gave other results than the CPU (cosine {cosine:F6})";
            }
        }

        return null;
    }

    /// <summary>Runs the model once into CPU arrays, as the backends do (a GPU provider may otherwise return GPU memory).</summary>
    private static float[][] RunOnce(InferenceSession session, OrtValue input)
    {
        var names = session.OutputNames.ToArray();
        var outputs = names.Select(n => new float[Patches * RowSize(session.OutputMetadata[n].Dimensions)]).ToArray();
        var values = names.Select((n, i) => OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            outputs[i].AsMemory(), [Patches, .. session.OutputMetadata[n].Dimensions.Skip(1).Select(d => (long)d)])).ToArray();
        try
        {
            using var runOptions = new RunOptions();
            session.Run(runOptions, [session.InputNames[0]], [input], names, values);
        }
        finally
        {
            foreach (var v in values) v.Dispose();
        }

        return outputs;
    }

    private static int RowSize(int[] dimensions) => dimensions.Skip(1).Aggregate(1, (a, d) => a * d);

    /// <summary>The smallest cosine between matching rows of two outputs with <paramref name="rows"/> rows.</summary>
    internal static double MinRowCosine(ReadOnlySpan<float> expected, ReadOnlySpan<float> actual, int rows)
    {
        if (expected.Length != actual.Length || expected.Length % rows != 0) return double.NaN;
        var width = expected.Length / rows;
        var min = double.MaxValue;
        for (var r = 0; r < rows; r++)
        {
            double dot = 0, ne = 0, na = 0;
            for (var i = r * width; i < (r + 1) * width; i++)
            {
                dot += (double)expected[i] * actual[i];
                ne += (double)expected[i] * expected[i];
                na += (double)actual[i] * actual[i];
            }

            // Two all-zero rows agree.
            var cosine = ne == 0 && na == 0 ? 1 : dot / Math.Sqrt(ne * na);
            min = Math.Min(min, cosine);
        }

        return min;
    }

    /// <summary>A fixed input in the range of log-mel bands (0 to about 4).</summary>
    private static float[] Input(int length)
    {
        var data = new float[length];
        for (var i = 0; i < length; i++)
            data[i] = 2f + 2f * MathF.Sin(i * 0.37f) * MathF.Cos(i * 0.011f);
        return data;
    }
}
