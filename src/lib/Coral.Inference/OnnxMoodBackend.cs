using Microsoft.ML.OnnxRuntime;
using static Coral.Inference.MoodModel;

namespace Coral.Inference;

/// <summary>MusiCNN, the three mood heads and the DEAM head (optional) on ONNX Runtime, one thread per call on the CPU.</summary>
public sealed class OnnxMoodBackend : IMoodBackend
{
    private readonly InferenceSession _backbone;
    private readonly InferenceSession[] _heads;
    private readonly InferenceSession? _deam;
    private readonly int[] _headIndex = [AggressiveIndex, RelaxedIndex, HappyIndex];
    private readonly RunOptions _runOptions = new();
    private readonly bool _isGpu;
    private readonly bool _fixedShapes;
    private readonly OnnxSessions _sessions;
    private readonly RunGate _gate = new();
    private readonly CancellationTokenRegistration _stop;

    /// <param name="directory">The folder with <see cref="MoodModel"/>'s files.</param>
    /// <param name="memoryArena">ONNX Runtime's CPU arena (see <see cref="OnnxEmbeddingBackend"/>).</param>
    /// <param name="valenceEnergy">Whether to load the DEAM head (<see cref="MoodModel.DeamFileName"/>).</param>
    public OnnxMoodBackend(string directory, bool memoryArena, bool valenceEnergy = false)
        : this(directory, OnnxSessions.Cpu(memoryArena), valenceEnergy)
    {
    }

    /// <summary>MusiCNN on the provider <paramref name="sessions"/> chose; the heads, tiny, on the CPU.</summary>
    public OnnxMoodBackend(string directory, OnnxSessions sessions, bool valenceEnergy = false)
    {
        _sessions = sessions;
        _isGpu = sessions.Provider.IsGpu;
        _fixedShapes = sessions.Provider.FixedShapes;
        _backbone = sessions.Open(Path.Combine(directory, BackboneFileName), PatchesPerTrack);
        _heads = new[] { AggressiveFileName, RelaxedFileName, HappyFileName }
            .Select(file => sessions.OpenOnCpu(Path.Combine(directory, file)))
            .ToArray();
        if (valenceEnergy)
            _deam = sessions.OpenOnCpu(Path.Combine(directory, DeamFileName));
        _stop = sessions.Stopping.Register(() => _runOptions.Terminate = true);
    }

    public bool HasValenceEnergy => _deam != null;

    public void Run(float[] patches, int count, float[] moods) => _gate.Run(() => RunModels(patches, count, moods));

    private void RunModels(float[] patches, int count, float[] moods)
    {
        // On a GPU, padded to a fixed size as in OnnxEmbeddingBackend: a short track has fewer patches.
        var rows = _isGpu ? GpuBatch.Rows(count, PatchesPerTrack, patches.Length / PatchSize, int.MaxValue, _fixedShapes) : count;
        var all = new float[rows * EmbeddingDimensions];
        // On the CPU one patch per call: as fast as all 12 together, and 45 MB of working memory instead of 270 MB.
        var perCall = _isGpu ? rows : 1;
        for (var first = 0; first < rows; first += perCall)
        {
            using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
                patches.AsMemory(first * PatchSize, perCall * PatchSize), [perCall, PatchFrames, EmbeddingModel.Bands]);
            using var output = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
                all.AsMemory(first * EmbeddingDimensions, perCall * EmbeddingDimensions), [perCall, EmbeddingDimensions]);
            _sessions.Invoke(() => _backbone.Run(_runOptions, [_backbone.InputNames[0]], [input], ["embeddings"], [output]));
        }

        var embeddings = rows == count ? all : all.AsSpan(0, count * EmbeddingDimensions).ToArray();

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

    /// <summary>As <see cref="OnnxEmbeddingBackend.Dispose"/>.</summary>
    public void Dispose()
    {
        _stop.Dispose();
        _runOptions.Terminate = true;
        _gate.Close();
        _runOptions.Dispose();
        _backbone.Dispose();
        foreach (var head in _heads) head.Dispose();
        _deam?.Dispose();
    }
}
