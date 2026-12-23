using System.Diagnostics;
using Coral.Api.EmbeddedTests;
using Microsoft.ML.OnnxRuntime;

namespace Coral.Inference.Tests;

/// <summary>
/// Stopping in the middle of a model call. ONNX Runtime frees a session that is in use, and the process then crashes (this
/// test run too, if these ever fail).
/// </summary>
public class StopTests
{
    /// <summary>Far less than one call of <see cref="SlowModel"/>, about 13 s.</summary>
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    /// <summary>A "GPU" that is the CPU: its calls go through the GPU thread.</summary>
    private sealed class CpuAsGpu : IProviderSource
    {
        public IReadOnlyList<string> Available() => [ExecutionProvider.Cuda.Name];
        public void Append(SessionOptions options, ExecutionProvider provider) { }
    }

    private static OnnxSessions Sessions(bool gpu, CancellationToken stopping = default) => gpu
        ? OnnxSessions.Choose(false, new CpuAsGpu(), _ => null, stopping)
        : OnnxSessions.Cpu(false, stopping);

    private static string Model()
    {
        var path = Path.Combine(Path.GetTempPath(), $"coral-slow-{Guid.NewGuid():N}.onnx");
        SlowModel.Write(path);
        return path;
    }

    /// <summary>Two calls: on the GPU thread one runs and one waits its turn.</summary>
    private static Task[] Run(OnnxEmbeddingBackend backend) => Enumerable.Range(0, 2).Select(_ => Task.Factory.StartNew(() =>
        backend.Run(new float[EmbeddingModel.BatchSize * EmbeddingModel.PatchSize], EmbeddingModel.BatchSize,
            new float[EmbeddingModel.BatchSize * EmbeddingModel.Dimensions]), TaskCreationOptions.LongRunning)).ToArray();

    /// <summary>The model is loaded, so processor time spent now is a call running.</summary>
    private static async Task UntilItRuns()
    {
        using var process = Process.GetCurrentProcess();
        var start = process.TotalProcessorTime;
        while (process.TotalProcessorTime - start < TimeSpan.FromSeconds(1))
        {
            await Task.Delay(20);
            process.Refresh();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_DuringACall_EndsItAndThenFreesTheModel(bool gpu)
    {
        var model = Model();
        var sessions = Sessions(gpu);
        var backend = new OnnxEmbeddingBackend(model, sessions);
        var calls = Run(backend);
        await UntilItRuns();

        var clock = Stopwatch.StartNew();
        backend.Dispose();
        // The calls have left the model before Dispose returns.
        sessions.Dispose();
        Assert.True(clock.Elapsed < Soon, $"Dispose took {clock.Elapsed}");
        foreach (var call in calls) await Assert.ThrowsAnyAsync<Exception>(() => call.WaitAsync(Soon));
        Assert.Throws<ObjectDisposedException>(() => backend.Run(new float[EmbeddingModel.PatchSize], 1, new float[EmbeddingModel.Dimensions]));
        backend.Dispose();
        File.Delete(model);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Stopping_EndsTheCallsThatRun(bool gpu)
    {
        var model = Model();
        using var stop = new CancellationTokenSource();
        using var sessions = Sessions(gpu, stop.Token);
        using var backend = new OnnxEmbeddingBackend(model, sessions);
        var calls = Run(backend);
        await UntilItRuns();

        stop.Cancel();
        foreach (var call in calls) await Assert.ThrowsAsync<OnnxRuntimeException>(() => call.WaitAsync(Soon));
    }

    [Fact]
    public void Stopping_WhileAGpuIsChecked_DoesntFallBackToTheCpu()
    {
        using var stop = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => OnnxSessions.Choose(false, new CpuAsGpu(), sessions =>
        {
            stop.Cancel();
            sessions.OpenOnCpu("not opened.onnx");
            return null;
        }, stop.Token));
    }

    [Fact]
    public async Task RunGate_ClosesOnceEveryCallHasLeft()
    {
        var gate = new RunGate();
        var inside = new TaskCompletionSource();
        var leave = new TaskCompletionSource();
        var call = Task.Run(() => gate.Run(() =>
        {
            inside.SetResult();
            leave.Task.Wait();
        }));
        await inside.Task;

        var close = Task.Run(gate.Close);
        // Closed to new calls at once, and still waiting for the one inside.
        while (Record.Exception(() => gate.Run(() => { })) is not ObjectDisposedException) await Task.Yield();
        Assert.False(close.IsCompleted);
        leave.SetResult();
        await Task.WhenAll(call, close).WaitAsync(Soon);
    }
}
