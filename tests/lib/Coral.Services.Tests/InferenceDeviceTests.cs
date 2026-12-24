using Coral.Configuration.Models;
using Coral.Inference;
using Microsoft.ML.OnnxRuntime;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Inference:Device: where the models run, and the line logged about it. No GPU needed.</summary>
public class InferenceDeviceTests
{
    [Fact]
    public void Default_IsAuto() => Assert.Equal(InferenceDevice.Auto, new InferenceSettings().Device);

    [Fact]
    public void StoredValue_IsReadByName()
    {
        var config = System.Text.Json.JsonSerializer.Deserialize<ServerConfiguration>(
            """{ "Inference": { "Device": "Cpu" } }""")!;

        Assert.Equal(InferenceDevice.Cpu, config.Inference.Device);
        Assert.Contains("\"Device\":\"Cpu\"", System.Text.Json.JsonSerializer.Serialize(config.Inference));
    }

    [Fact]
    public void Cpu_NeverAsksForAGpu()
    {
        var choice = InferenceService.ChooseSessions(InferenceDevice.Cpu, false, new FakeProviders { Throws = true },
            _ => throw new InvalidOperationException("must not be checked"));

        Assert.Equal(ExecutionProvider.Cpu, choice.Sessions.Provider);
        Assert.Equal("Analysis runs on the CPU (Inference:Device is Cpu).", choice.Log);
    }

    [Fact]
    public void Auto_WithAWorkingGpu_UsesIt()
    {
        var choice = InferenceService.ChooseSessions(InferenceDevice.Auto, false, new FakeProviders("CUDAExecutionProvider"), _ => null);

        Assert.Equal(ExecutionProvider.Cuda, choice.Sessions.Provider);
        Assert.Equal("Analysis runs on the GPU with ONNX Runtime's CUDA provider.", choice.Log);
    }

    [Fact]
    public void Auto_WithoutAGpu_FallsBackWithOneLine()
    {
        var choice = InferenceService.ChooseSessions(InferenceDevice.Auto, false, new FakeProviders("CPUExecutionProvider"), _ => null);

        Assert.Equal(ExecutionProvider.Cpu, choice.Sessions.Provider);
        Assert.Equal("Analysis runs on the CPU: no GPU could be used (this build of ONNX Runtime has no GPU provider).", choice.Log);
    }

    [Fact]
    public void Gpu_ThatFails_FallsBackWithAWarning()
    {
        var choice = InferenceService.ChooseSessions(InferenceDevice.Gpu, false, new FakeProviders("CUDAExecutionProvider"),
            _ => throw new DllNotFoundException("cudnn64_9.dll is missing"));

        Assert.Equal(ExecutionProvider.Cpu, choice.Sessions.Provider);
        Assert.StartsWith("Warning: Inference:Device is Gpu. Analysis runs on the CPU", choice.Log);
        Assert.Contains("cudnn64_9.dll is missing", choice.Log);
    }

    [Fact]
    public void Auto_WithCoreMlButNoMetalGpu_FallsBackWithTheReason()
    {
        var source = new FakeProviders("CoreMLExecutionProvider") { UnusableReason = OrtProviderSource.NoMetalGpu };

        var choice = InferenceService.ChooseSessions(InferenceDevice.Auto, false, source,
            _ => throw new InvalidOperationException("must not be checked"));

        Assert.Equal(ExecutionProvider.Cpu, choice.Sessions.Provider);
        Assert.Equal("Analysis runs on the CPU: no GPU could be used (CoreML: Metal finds no GPU on this Mac).", choice.Log);
    }

    private sealed class FakeProviders(params string[] available) : IProviderSource
    {
        public bool Throws { get; init; }
        public string? UnusableReason { get; init; }

        public string? Unusable(ExecutionProvider provider) => UnusableReason;

        public IReadOnlyList<string> Available() => Throws ? throw new InvalidOperationException("broken") : available;

        public void Append(SessionOptions options, ExecutionProvider provider)
        {
        }
    }
}
