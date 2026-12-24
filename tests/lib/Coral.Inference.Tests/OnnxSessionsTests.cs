using Coral.Inference.GpuRuntime;
using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference.Tests;

/// <summary>Which execution provider the models get, with a fake ONNX Runtime: no GPU needed.</summary>
public class OnnxSessionsTests
{
    [Fact]
    public void NoGpuProviderInTheBuild_Cpu()
    {
        var source = new FakeProviders("CPUExecutionProvider", "AzureExecutionProvider");
        var checkedProviders = new List<string>();

        var sessions = OnnxSessions.Choose(false, source, s =>
        {
            checkedProviders.Add(s.Provider.Name);
            return null;
        });

        Assert.Equal(ExecutionProvider.Cpu, sessions.Provider);
        Assert.Equal("this build of ONNX Runtime has no GPU provider", sessions.FallbackReason);
        Assert.Empty(checkedProviders);
    }

    [Fact]
    public void GpuThatPassesTheCheck_IsUsed()
    {
        var sessions = OnnxSessions.Choose(false, new FakeProviders("CUDAExecutionProvider", "CPUExecutionProvider"), _ => null);

        Assert.Equal(ExecutionProvider.Cuda, sessions.Provider);
        Assert.True(sessions.Provider.IsGpu);
        Assert.Null(sessions.FallbackReason);
    }

    [Fact]
    public void GpuThatThrows_FallsBackToCpu_WithTheReason()
    {
        var sessions = OnnxSessions.Choose(false, new FakeProviders("CUDAExecutionProvider"),
            _ => throw new DllNotFoundException("cublasLt64_13.dll is missing"));

        Assert.Equal(ExecutionProvider.Cpu, sessions.Provider);
        Assert.Contains("CUDA: ", sessions.FallbackReason);
        Assert.Contains("cublasLt64_13.dll is missing", sessions.FallbackReason);
    }

    [Fact]
    public void GpuWithOtherResults_FallsBackToCpu()
    {
        var sessions = OnnxSessions.Choose(false, new FakeProviders("DmlExecutionProvider"), _ => "cosine 0.5");

        Assert.Equal(ExecutionProvider.Cpu, sessions.Provider);
        Assert.Equal("DirectML: cosine 0.5", sessions.FallbackReason);
    }

    [Fact]
    public void FirstGpuFails_NextOneIsTried_InOrder()
    {
        var tried = new List<string>();
        var source = new FakeProviders("CPUExecutionProvider", "DmlExecutionProvider", "CUDAExecutionProvider");

        var sessions = OnnxSessions.Choose(false, source, s =>
        {
            tried.Add(s.Provider.DisplayName);
            return s.Provider == ExecutionProvider.Cuda ? "no kernel image for this GPU" : null;
        });

        Assert.Equal(["CUDA", "DirectML"], tried);
        Assert.Equal(ExecutionProvider.DirectMl, sessions.Provider);
    }

    [Fact]
    public void ProvidersCannotBeListed_Cpu()
    {
        var sessions = OnnxSessions.Choose(false, new FakeProviders { Throws = true }, _ => null);

        Assert.Equal(ExecutionProvider.Cpu, sessions.Provider);
        Assert.Contains("could not list its providers", sessions.FallbackReason);
    }

    [Fact]
    public void Open_OnAGpuThatCannotBeAdded_Throws()
    {
        var sessions = OnnxSessions.Choose(false, new FakeProviders("CUDAExecutionProvider") { AppendThrows = true }, _ => null);

        Assert.Throws<InvalidOperationException>(() => sessions.Open("model.onnx", 128));
    }

    [Fact]
    public void GpuProviders_GetLargerBatches()
    {
        Assert.Equal(EmbeddingModel.BatchSize, ExecutionProvider.Cpu.BatchSize);
        Assert.All(ExecutionProvider.Gpus, p => Assert.True(p.IsGpu && p.BatchSize > EmbeddingModel.BatchSize));
    }

    [Fact]
    public void MinRowCosine_SameRows_One() =>
        Assert.Equal(1, ProviderCheck.MinRowCosine([1, 2, 3, 4, 0, 0], [1, 2, 3, 4, 0, 0], 3), 6);

    [Fact]
    public void MinRowCosine_IsTheWorstRow()
    {
        // Row 0 matches; row 1 points the other way.
        var cosine = ProviderCheck.MinRowCosine([1, 0, 0, 1], [1, 0, 0, -1], 2);

        Assert.Equal(-1, cosine, 6);
    }

    [Fact]
    public void MinRowCosine_DifferentLengths_NaN() =>
        Assert.True(double.IsNaN(ProviderCheck.MinRowCosine([1, 2], [1, 2, 3], 1)));

    [SkippableFact]
    public void Check_CpuAgainstCpu_Passes()
    {
        // A "GPU" that is the CPU: the check runs the real model twice and finds the same outputs.
        // Find the model first: inside the check, Choose would catch the skip and fall back to the CPU.
        var model = TestModel.Path();
        var sessions = OnnxSessions.Choose(false, new FakeProviders("CUDAExecutionProvider") { AppendNothing = true },
            s => ProviderCheck.Run(s, [new(model, s.Provider.BatchSize)]));

        Assert.Equal(ExecutionProvider.Cuda, sessions.Provider);
    }

    [SkippableFact]
    public void Check_WithFixedShapes_RunsTheFixedBatch()
    {
        // CoreML compiles one batch size: the session's batch dimension is fixed, and the check runs that many rows.
        var model = TestModel.Path();
        var sessions = OnnxSessions.Choose(false, new FakeProviders("CoreMLExecutionProvider") { AppendNothing = true },
            s => ProviderCheck.Run(s, [new(model, s.Provider.BatchSize)]));

        Assert.Equal(ExecutionProvider.CoreMl, sessions.Provider);
        Assert.Null(sessions.FallbackReason);
    }

    [Fact]
    public void CoreMl_IsTriedAfterTheOtherGpus_WithFixedShapes()
    {
        var tried = new List<string>();
        var sessions = OnnxSessions.Choose(false, new FakeProviders("CoreMLExecutionProvider", "CPUExecutionProvider"), s =>
        {
            tried.Add(s.Provider.DisplayName);
            return null;
        });

        Assert.Equal(["CoreML"], tried);
        Assert.Equal(ExecutionProvider.CoreMl, sessions.Provider);
        Assert.True(sessions.Provider.FixedShapes);
        Assert.Equal([ExecutionProvider.Cuda, ExecutionProvider.DirectMl, ExecutionProvider.CoreMl], ExecutionProvider.Gpus);
        Assert.False(ExecutionProvider.Cuda.FixedShapes);
    }

    [Fact]
    public void UnusableGpu_IsNeverTried_Cpu_WithTheReason()
    {
        // CoreML without a Metal GPU ends the process at the first model call, so the check must not run on it.
        var tried = new List<string>();
        var source = new FakeProviders("CUDAExecutionProvider", "CoreMLExecutionProvider") { Unusable = ExecutionProvider.CoreMl };

        var sessions = OnnxSessions.Choose(false, source, s =>
        {
            tried.Add(s.Provider.DisplayName);
            return "no kernel image for this GPU";
        });

        Assert.Equal(["CUDA"], tried);
        Assert.Equal(ExecutionProvider.Cpu, sessions.Provider);
        Assert.Equal("CUDA: no kernel image for this GPU; CoreML: unusable here", sessions.FallbackReason);
    }

    [Fact]
    public void UnusableGpu_TheNextOneIsUsed()
    {
        var source = new FakeProviders("CUDAExecutionProvider", "CoreMLExecutionProvider") { Unusable = ExecutionProvider.Cuda };

        using var sessions = OnnxSessions.Choose(false, source, _ => null);

        Assert.Equal(ExecutionProvider.CoreMl, sessions.Provider);
        Assert.Null(sessions.FallbackReason);
    }

    [Fact]
    public void OnnxRuntime_CoreMl_IsUnusableOnlyWithoutAMetalGpu()
    {
        IProviderSource source = new OrtProviderSource();

        Assert.Equal(AppleGpu.HasMetalGpu() ? null : OrtProviderSource.NoMetalGpu, source.Unusable(ExecutionProvider.CoreMl));
        Assert.Null(source.Unusable(ExecutionProvider.Cuda));
        Assert.Null(source.Unusable(ExecutionProvider.DirectMl));
        if (!OperatingSystem.IsMacOS()) Assert.False(AppleGpu.HasMetalGpu());
    }

    [Theory]
    [InlineData(1, 16)]
    [InlineData(12, 16)]
    [InlineData(17, 32)]
    [InlineData(100, 128)]
    [InlineData(128, 128)]
    public void GpuBatch_PadsToAFewFixedSizes(int count, int rows) =>
        Assert.Equal(rows, GpuBatch.Rows(count, 128, 128, 128));

    [Theory]
    [InlineData(1, 128, 128)]
    [InlineData(100, 128, 128)]
    [InlineData(5, 12, 12)]
    public void GpuBatch_FixedSize_AlwaysTheLargest(int count, int largest, int rows) =>
        Assert.Equal(rows, GpuBatch.Rows(count, largest, 128, 128, fixedSize: true));

    [Fact]
    public void GpuBatch_NeverPadsPastTheBuffers()
    {
        Assert.Equal(12, GpuBatch.Rows(5, 12, 12, int.MaxValue));
        Assert.Equal(20, GpuBatch.Rows(20, 128, 24, 128));
    }

    [Fact]
    public async Task GpuRunner_RunsEveryCallOnOneThread_AndRethrows()
    {
        using var runner = new GpuRunner();
        var threads = new System.Collections.Concurrent.ConcurrentBag<int>();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            runner.Invoke(() => threads.Add(Environment.CurrentManagedThreadId)))));

        Assert.Single(threads.Distinct());
        Assert.Throws<InvalidOperationException>(() => runner.Invoke(() => throw new InvalidOperationException("model failed")));
    }

    [Fact]
    public void Cpu_RunsCallsInPlace()
    {
        using var sessions = OnnxSessions.Cpu(false);
        var thread = -1;

        sessions.Invoke(() => thread = Environment.CurrentManagedThreadId);

        Assert.Equal(Environment.CurrentManagedThreadId, thread);
    }

    private sealed class FakeProviders(params string[] available) : IProviderSource
    {
        public bool Throws { get; init; }
        public bool AppendThrows { get; init; }
        public bool AppendNothing { get; init; }
        public ExecutionProvider? Unusable { get; init; }

        string? IProviderSource.Unusable(ExecutionProvider provider) => provider == Unusable ? "unusable here" : null;

        public IReadOnlyList<string> Available() =>
            Throws ? throw new InvalidOperationException("broken") : available;

        public void Append(SessionOptions options, ExecutionProvider provider)
        {
            if (AppendThrows) throw new InvalidOperationException($"{provider.Name} could not be added");
            if (!AppendNothing) throw new InvalidOperationException("this test opens no session");
        }
    }
}
