using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>Windows QA: a second launch brings the running Coral forward instead of starting another process.</summary>
public class SingleInstanceTests
{
    [Fact]
    public async Task ASecondLaunchSignalsTheFirstInsteadOfRunning()
    {
        var name = $"t{Guid.NewGuid():N}";
        using var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        var asked = new TaskCompletionSource();
        first.Listen(() => asked.TrySetResult());

        Assert.Null(SingleInstance.TryAcquire(name));
        Assert.True(SingleInstance.SignalExisting(name));
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // It keeps listening for the next launch.
        asked = new TaskCompletionSource();
        Assert.True(SingleInstance.SignalExisting(name));
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void NobodyRunningMeansNothingToSignal() =>
        Assert.False(SingleInstance.SignalExisting($"t{Guid.NewGuid():N}", timeoutMs: 200));
}
