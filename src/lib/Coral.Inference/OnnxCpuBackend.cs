using Microsoft.ML.OnnxRuntime;
using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference;

/// <summary>
/// ONNX Runtime on the CPU. One session shared by all workers (<see cref="InferenceSession.Run(RunOptions, IReadOnlyCollection{string}, IReadOnlyCollection{OrtValue}, IReadOnlyCollection{string}, IReadOnlyCollection{OrtValue})"/>
/// is thread-safe); one thread per call, because the parallelism comes from running several tracks at once.
/// </summary>
public sealed class OnnxCpuBackend : IEmbeddingBackend
{
    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions = new();
    private readonly string[] _inputNames;
    private readonly string[] _outputNames;

    /// <param name="modelPath">Coral's Discogs-EffNet ONNX file (1280-dim output, dynamic batch).</param>
    /// <param name="memoryArena">
    /// ONNX Runtime's CPU arena. On, it keeps the largest allocation each concurrent call ever made (about 1 GB
    /// committed after 10 workers); off, memory goes back after each call.
    /// </param>
    public OnnxCpuBackend(string modelPath, bool memoryArena)
    {
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = 1,
            EnableCpuMemArena = memoryArena,
        };
        _session = new InferenceSession(modelPath, options);
        _inputNames = [_session.InputNames[0]];
        _outputNames = [_session.OutputNames[0]];
    }

    public string Name => "CPU";

    public void Run(float[] patches, int count, float[] embeddings)
    {
        using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            patches.AsMemory(0, count * PatchSize), [count, PatchFrames, Bands]);
        using var output = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            embeddings.AsMemory(0, count * Dimensions), [count, Dimensions]);
        _session.Run(_runOptions, _inputNames, [input], _outputNames, [output]);
    }

    public void Dispose()
    {
        _runOptions.Dispose();
        _session.Dispose();
    }
}
