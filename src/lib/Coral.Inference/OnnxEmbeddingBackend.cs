using Microsoft.ML.OnnxRuntime;
using static Coral.Inference.EmbeddingModel;

namespace Coral.Inference;

/// <summary>
/// Coral's EffNet on ONNX Runtime, on the provider <see cref="OnnxSessions"/> chose. One session shared by all
/// workers (<see cref="InferenceSession.Run(RunOptions, IReadOnlyCollection{string}, IReadOnlyCollection{OrtValue}, IReadOnlyCollection{string}, IReadOnlyCollection{OrtValue})"/>
/// is thread-safe). On the CPU, one thread per call, because the parallelism comes from running several tracks at once.
/// </summary>
public sealed class OnnxEmbeddingBackend : IEmbeddingBackend
{
    private readonly InferenceSession _session;
    private readonly RunOptions _runOptions = new();
    private readonly string[] _inputNames;
    private readonly string[] _outputNames;
    private readonly ExecutionProvider _provider;
    private readonly OnnxSessions _sessions;
    private readonly RunGate _gate = new();
    private readonly CancellationTokenRegistration _stop;

    /// <param name="modelPath">Coral's Discogs-EffNet ONNX file (1280-dim output, dynamic batch).</param>
    /// <param name="memoryArena">
    /// ONNX Runtime's CPU arena. On, it keeps the largest allocation each concurrent call ever made (about 1 GB
    /// committed after 10 workers); off, memory goes back after each call.
    /// </param>
    public OnnxEmbeddingBackend(string modelPath, bool memoryArena) : this(modelPath, OnnxSessions.Cpu(memoryArena))
    {
    }

    public OnnxEmbeddingBackend(string modelPath, OnnxSessions sessions)
    {
        _sessions = sessions;
        _provider = sessions.Provider;
        _session = sessions.Open(modelPath, _provider.BatchSize);
        _inputNames = [_session.InputNames[0]];
        _outputNames = [_session.OutputNames[0]];
        _stop = sessions.Stopping.Register(() => _runOptions.Terminate = true);
    }

    public string Name => _provider.DisplayName;

    public int BatchSize => _provider.BatchSize;

    public void Run(float[] patches, int count, float[] embeddings) => _gate.Run(() => RunModel(patches, count, embeddings));

    private void RunModel(float[] patches, int count, float[] embeddings)
    {
        // A GPU provider prepares each new batch size once, slowly (about 200 ms with CUDA), and a track's last batch
        // can have any size: on a GPU the batch is padded up to a few fixed sizes. The extra rows are whatever the
        // buffers hold; each patch's embedding depends on that patch only, and the extra ones are not read.
        var rows = _provider.IsGpu ? GpuBatch.Rows(count, BatchSize, patches.Length / PatchSize, embeddings.Length / Dimensions, _provider.FixedShapes) : count;
        using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            patches.AsMemory(0, rows * PatchSize), [rows, PatchFrames, Bands]);
        using var output = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance,
            embeddings.AsMemory(0, rows * Dimensions), [rows, Dimensions]);
        _sessions.Invoke(() => _session.Run(_runOptions, _inputNames, [input], _outputNames, [output]));
    }

    /// <summary>Ends the calls that are running (they throw), waits for them, then frees the model.</summary>
    public void Dispose()
    {
        _stop.Dispose();
        _runOptions.Terminate = true;
        _gate.Close();
        _runOptions.Dispose();
        _session.Dispose();
    }
}
