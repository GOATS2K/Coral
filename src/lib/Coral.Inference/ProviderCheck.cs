using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference;

/// <summary>A model to check, and the rows each call to it has on a provider with fixed shapes.</summary>
public sealed record CheckedModel(string Path, int Batch);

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
    public static string? Run(OnnxSessions sessions, IEnumerable<CheckedModel> models)
    {
        foreach (var model in models)
        {
            // A provider with fixed shapes runs only the batch it compiled for.
            var rows = sessions.Provider.FixedShapes ? model.Batch : Patches;
            using var cpu = sessions.OpenOnCpu(model.Path);
            using var candidate = sessions.Open(model.Path, model.Batch);
            var input = cpu.InputMetadata.Values.First();
            var frames = input.Dimensions[1];
            var bands = input.Dimensions[2];
            var data = Input(rows * frames * bands);
            using var value = OrtValue.CreateTensorValueFromMemory(data, [rows, frames, bands]);
            var expected = RunOnce(cpu, value, rows);
            var actual = RunOnce(candidate, value, rows);
            for (var o = 0; o < expected.Length; o++)
            {
                var cosine = MinRowCosine(expected[o], actual[o], rows);
                if (!(cosine >= MinCosine))
                    return $"{Path.GetFileName(model.Path)} gave other results than the CPU (cosine {cosine:F6})";
            }
        }

        return null;
    }

    /// <summary>Runs the model once into CPU arrays, as the backends do (a GPU provider may otherwise return GPU memory).</summary>
    private static float[][] RunOnce(InferenceSession session, OrtValue input, int rows)
    {
        var names = session.OutputNames.ToArray();
        var outputs = names.Select(n => new float[rows * RowSize(session.OutputMetadata[n].Dimensions)]).ToArray();
        var values = names.Select((n, i) => OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            outputs[i].AsMemory(), [rows, .. session.OutputMetadata[n].Dimensions.Skip(1).Select(d => (long)d)])).ToArray();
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
