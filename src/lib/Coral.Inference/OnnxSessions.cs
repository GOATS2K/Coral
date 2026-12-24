using Coral.Inference.GpuRuntime;
using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference;

/// <summary>An ONNX Runtime execution provider Coral can put the models on.</summary>
/// <param name="Name">ONNX Runtime's name for it, as GetAvailableProviders lists it.</param>
/// <param name="DisplayName">For logs.</param>
/// <param name="BatchSize">EffNet patches per model call on it.</param>
/// <param name="FixedShapes">
/// It compiles each model for one input shape: every call runs the same batch size (EffNet <see cref="BatchSize"/>,
/// MusiCNN <see cref="MoodModel.PatchesPerTrack"/>), set when the session opens.
/// </param>
public sealed record ExecutionProvider(string Name, string DisplayName, bool IsGpu, int BatchSize, bool FixedShapes = false)
{
    public static readonly ExecutionProvider Cpu = new("CPUExecutionProvider", "CPU", false, EmbeddingModel.BatchSize);

    // GPUs want large batches: on an RTX 3080 with CUDA, EffNet took 0.67 ms per patch at 16 and 0.12 ms at 128.
    public static readonly ExecutionProvider Cuda = new("CUDAExecutionProvider", "CUDA", true, GpuBatchSize);
    public static readonly ExecutionProvider DirectMl = new("DmlExecutionProvider", "DirectML", true, GpuBatchSize);

    // Apple Silicon, in the macOS package. On an M1 Pro (24 tracks, 8 workers) analysis went from 2.2 to 4.5 tracks/s
    // and from 2.0 to 0.3 CPU-seconds per track, with the CPU's embeddings (cosine 1.0000000). Its ML Program format
    // ran on the GPU; the Neural Engine was no faster than the CPU for it.
    public static readonly ExecutionProvider CoreMl = new("CoreMLExecutionProvider", "CoreML", true, GpuBatchSize, FixedShapes: true);

    /// <summary>
    /// The GPU providers Coral tries, in order. Only the ones the ONNX Runtime package was built with are tried.
    /// </summary>
    public static readonly IReadOnlyList<ExecutionProvider> Gpus = [Cuda, DirectMl, CoreMl];

    private const int GpuBatchSize = 128;
}

/// <summary>What ONNX Runtime offers: the providers in the loaded package, and how a session gets one.</summary>
public interface IProviderSource
{
    IReadOnlyList<string> Available();

    /// <exception cref="Exception">The provider could not be added (for example its native libraries are missing).</exception>
    void Append(SessionOptions options, ExecutionProvider provider);

    /// <summary>
    /// Why the provider must not even be tried on this computer, or null. For a provider that would end the process
    /// where another one throws.
    /// </summary>
    string? Unusable(ExecutionProvider provider) => null;
}

/// <summary>ONNX Runtime itself.</summary>
public sealed class OrtProviderSource : IProviderSource
{
    public const string NoMetalGpu = "Metal finds no GPU on this Mac";

    public IReadOnlyList<string> Available() => OrtEnv.Instance().GetAvailableProviders();

    public string? Unusable(ExecutionProvider provider) =>
        provider == ExecutionProvider.CoreMl && !AppleGpu.HasMetalGpu() ? NoMetalGpu : null;

    public void Append(SessionOptions options, ExecutionProvider provider)
    {
        if (provider == ExecutionProvider.Cuda)
        {
            using var cuda = new OrtCUDAProviderOptions();
            cuda.UpdateOptions(new Dictionary<string, string>
            {
                // TF32 rounds inputs to 10 bits of mantissa: off, so the GPU's results stay close to the CPU's.
                ["use_tf32"] = "0",
                // Batches come in many sizes (a track's last batch); an exhaustive search would run for each one.
                ["cudnn_conv_algo_search"] = "HEURISTIC",
            });
            options.AppendExecutionProvider_CUDA(cuda);
        }
        else if (provider == ExecutionProvider.DirectMl)
        {
            // DirectML needs both (ONNX Runtime's DirectML documentation).
            options.EnableMemoryPattern = false;
            options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            options.AppendExecutionProvider_DML();
        }
        else if (provider == ExecutionProvider.CoreMl)
        {
            // ML Program: the NeuralNetwork format ran EffNet with fp16 rounding and couldn't compile MusiCNN.
            options.AppendExecutionProvider("CoreML", new Dictionary<string, string>
            {
                ["ModelFormat"] = "MLProgram",
                ["MLComputeUnits"] = "ALL",
            });
        }
    }
}

/// <summary>
/// Opens the models' ONNX Runtime sessions on one execution provider, chosen once by <see cref="Choose"/>. A GPU
/// that can't be used falls back to the CPU: analysis never stops for it. On a GPU, the model calls all run on one
/// thread (<see cref="GpuRunner"/>).
/// </summary>
public sealed class OnnxSessions : IDisposable
{
    private readonly IProviderSource _source;
    private readonly bool _memoryArena;
    private readonly GpuRunner? _runner;

    private OnnxSessions(IProviderSource source, ExecutionProvider provider, bool memoryArena, string? fallbackReason,
        CancellationToken stopping, bool chosen = false)
    {
        Stopping = stopping;
        _source = source;
        Provider = provider;
        _memoryArena = memoryArena;
        FallbackReason = fallbackReason;
        if (chosen && provider.IsGpu) _runner = new GpuRunner();
    }

    public ExecutionProvider Provider { get; }

    /// <summary>The server is stopping: models stop loading, and calls into them end early.</summary>
    internal CancellationToken Stopping { get; }

    /// <summary>Why <see cref="Choose"/> fell back to the CPU, or null.</summary>
    public string? FallbackReason { get; }

    /// <summary>The CPU only.</summary>
    public static OnnxSessions Cpu(bool memoryArena, CancellationToken stopping = default) =>
        new(new OrtProviderSource(), ExecutionProvider.Cpu, memoryArena, null, stopping);

    /// <summary>
    /// Picks the provider: the first GPU in <see cref="ExecutionProvider.Gpus"/> that the package has, that can be
    /// tried here (<see cref="IProviderSource.Unusable"/>), that opens and that passes <paramref name="check"/>; else the CPU.
    /// </summary>
    /// <param name="check">Tries the models on the candidate: null when they work, else why not. Exceptions count as failures.</param>
    /// <exception cref="OperationCanceledException"><paramref name="stopping"/> was cancelled during the check.</exception>
    public static OnnxSessions Choose(bool memoryArena, IProviderSource source, Func<OnnxSessions, string?> check,
        CancellationToken stopping = default)
    {
        IReadOnlyList<string> available;
        try
        {
            available = source.Available();
        }
        catch (Exception ex)
        {
            return CpuBecause($"ONNX Runtime could not list its providers: {ex.Message}");
        }

        var candidates = ExecutionProvider.Gpus.Where(p => available.Contains(p.Name)).ToList();
        if (candidates.Count == 0)
            return CpuBecause("this build of ONNX Runtime has no GPU provider");

        var reasons = new List<string>();
        foreach (var candidate in candidates)
        {
            if (source.Unusable(candidate) is { } unusable)
            {
                reasons.Add($"{candidate.DisplayName}: {unusable}");
                continue;
            }

            var sessions = new OnnxSessions(source, candidate, memoryArena, null, stopping);
            string? failure;
            try
            {
                failure = check(sessions);
            }
            catch (Exception ex)
            {
                // Not the GPU's fault: loading was cut short.
                stopping.ThrowIfCancellationRequested();
                failure = ex.Message;
            }

            if (failure == null) return new OnnxSessions(source, candidate, memoryArena, null, stopping, chosen: true);
            reasons.Add($"{candidate.DisplayName}: {failure}");
        }

        return CpuBecause(string.Join("; ", reasons));

        OnnxSessions CpuBecause(string reason) => new(source, ExecutionProvider.Cpu, memoryArena, reason, stopping);
    }

    /// <summary>Runs a model call: on the GPU thread for a chosen GPU, else right here.</summary>
    public void Invoke(Action run)
    {
        if (_runner == null) run();
        else _runner.Invoke(run);
    }

    public void Dispose() => _runner?.Dispose();

    /// <summary>Opens a session for the model on <see cref="Provider"/>.</summary>
    /// <param name="batch">
    /// The rows of every call, on a provider with <see cref="ExecutionProvider.FixedShapes"/>: the model's batch
    /// dimension, named "batch" (src/tools/embedding-model), is fixed to it.
    /// </param>
    public InferenceSession Open(string modelPath, int batch) => Open(modelPath, Provider, batch);

    /// <summary>Opens a session for the model on the CPU, whatever <see cref="Provider"/> is (to check a GPU against).</summary>
    public InferenceSession OpenOnCpu(string modelPath) => Open(modelPath, ExecutionProvider.Cpu, 0);

    private InferenceSession Open(string modelPath, ExecutionProvider provider, int batch)
    {
        Stopping.ThrowIfCancellationRequested();
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            // On the CPU the parallelism comes from running several tracks at once.
            IntraOpNumThreads = 1,
            EnableCpuMemArena = _memoryArena,
        };
        if (provider.FixedShapes) options.AddFreeDimensionOverrideByName("batch", batch);
        if (provider.IsGpu) _source.Append(options, provider);
        using var stop = Stopping.Register(() => options.SetLoadCancellationFlag(true));
        return new InferenceSession(modelPath, options);
    }
}
