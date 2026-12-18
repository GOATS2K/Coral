using Microsoft.ML.OnnxRuntime;
using static Coral.Inference.MoodModel;

namespace Coral.Inference;

/// <summary>MusiCNN, the three mood heads and the DEAM head (optional) on ONNX Runtime's CPU provider, one thread per call.</summary>
public sealed class OnnxMoodBackend : IMoodBackend
{
    private readonly InferenceSession _backbone;
    private readonly InferenceSession[] _heads;
    private readonly InferenceSession? _deam;
    private readonly int[] _headIndex = [AggressiveIndex, RelaxedIndex, HappyIndex];
    private readonly RunOptions _runOptions = new();

    /// <param name="directory">The folder with <see cref="MoodModel"/>'s files.</param>
    /// <param name="memoryArena">ONNX Runtime's CPU arena (see <see cref="OnnxCpuBackend"/>).</param>
    /// <param name="valenceEnergy">Whether to load the DEAM head (<see cref="MoodModel.DeamFileName"/>).</param>
    public OnnxMoodBackend(string directory, bool memoryArena, bool valenceEnergy = false)
    {
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = 1,
            EnableCpuMemArena = memoryArena,
        };
        _backbone = new InferenceSession(Path.Combine(directory, BackboneFileName), options);
        _heads = new[] { AggressiveFileName, RelaxedFileName, HappyFileName }
            .Select(file => new InferenceSession(Path.Combine(directory, file), options))
            .ToArray();
        if (valenceEnergy)
            _deam = new InferenceSession(Path.Combine(directory, DeamFileName), options);
    }

    public bool HasValenceEnergy => _deam != null;

    public void Run(float[] patches, int count, float[] moods)
    {
        var embeddings = new float[count * EmbeddingDimensions];
        using (var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
                   patches.AsMemory(0, count * PatchSize), [count, PatchFrames, EmbeddingModel.Bands]))
        using (var output = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
                   embeddings.AsMemory(), [count, EmbeddingDimensions]))
        {
            _backbone.Run(_runOptions, [_backbone.InputNames[0]], [input], ["embeddings"], [output]);
        }

        var scores = new float[count * 2];
        using var headInput = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            embeddings.AsMemory(), [count, EmbeddingDimensions]);
        for (var h = 0; h < _heads.Length; h++)
        {
            using var headOutput = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
                scores.AsMemory(), [count, 2]);
            _heads[h].Run(_runOptions, [_heads[h].InputNames[0]], [headInput], [_heads[h].OutputNames[0]], [headOutput]);
            for (var p = 0; p < count; p++)
                moods[p * ScoresPerPatch + h] = scores[p * 2 + _headIndex[h]];
        }

        if (_deam == null) return;
        using var deamOutput = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            scores.AsMemory(), [count, 2]);
        _deam.Run(_runOptions, [_deam.InputNames[0]], [headInput], [_deam.OutputNames[0]], [deamOutput]);
        for (var p = 0; p < count; p++)
        {
            moods[p * ScoresPerPatch + 3] = scores[p * 2 + ValenceIndex];
            moods[p * ScoresPerPatch + 4] = scores[p * 2 + EnergyIndex];
        }
    }

    public void Dispose()
    {
        _runOptions.Dispose();
        _backbone.Dispose();
        foreach (var head in _heads) head.Dispose();
        _deam?.Dispose();
    }
}
