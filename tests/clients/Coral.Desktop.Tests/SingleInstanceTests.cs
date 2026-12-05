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

    [Fact]
    public void ALaunchThatDoesntRunLeavesALineInTheLaunchesLog()
    {
        var dir = Path.Combine(Path.GetTempPath(), "coral-launch-tests", Guid.NewGuid().ToString("N"));
        Services.LogFile.Launch("first", dir);
        Services.LogFile.Launch("second", dir);
        var lines = File.ReadAllLines(Path.Combine(dir, "coral-desktop.launches.log"));
        Assert.Equal(2, lines.Length);
        Assert.EndsWith(" second", lines[1]);
    }

    [Fact]
    public void ADataFolderOverrideGetsItsOwnFolderAndItsOwnInstance()
    {
        var dir = Path.Combine(Path.GetTempPath(), "coral-data-" + Guid.NewGuid().ToString("N"));
        var over = AppData.Parse(dir);
        Assert.Equal(dir, AppData.RootFor(over));
        Assert.Null(AppData.Parse(""));
        Assert.EndsWith("Coral Desktop", AppData.RootFor(null));
        Assert.Equal(SingleInstance.DefaultName, AppData.InstanceNameFor(null));
        // A test copy holds its own lock while the user's Coral holds the default one.
        using var mine = SingleInstance.TryAcquire(AppData.InstanceNameFor(over) + Guid.NewGuid());
        Assert.NotNull(mine);
        Assert.NotEqual(AppData.InstanceNameFor(null), AppData.InstanceNameFor(over));
    }
}
