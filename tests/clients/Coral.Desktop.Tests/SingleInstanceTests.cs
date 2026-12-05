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

    [Fact]
    public void TheCacheLivesInThePlatformsCacheFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(Path.Combine(home, "Library", "Caches", "Coral Desktop"), AppData.CacheFor(null, mac: true, linux: false, xdg: null));
        Assert.Equal(Path.Combine(home, ".cache", "Coral Desktop"), AppData.CacheFor(null, mac: false, linux: true, xdg: null));
        Assert.Equal(Path.Combine("/x/cache", "Coral Desktop"), AppData.CacheFor(null, mac: false, linux: true, xdg: "/x/cache"));
        Assert.Equal(Path.Combine(home, ".cache", "Coral Desktop"), AppData.CacheFor(null, mac: false, linux: true, xdg: "relative")); // XDG: relative paths are ignored
        Assert.Equal(Path.Combine("/d", "cache"), AppData.CacheFor("/d", mac: true, linux: false, xdg: null));
    }

    [Fact]
    public void AnOldCacheMovesOnceAndANewOneIsKept()
    {
        var root = Path.Combine(Path.GetTempPath(), "coral-cache-move-" + Guid.NewGuid().ToString("N"));
        var old = Path.Combine(root, "data", "cache");
        var cache = Path.Combine(root, "caches", "Coral Desktop");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "a.json"), "{}");
        AppData.MoveOldCache(old, cache);
        Assert.True(File.Exists(Path.Combine(cache, "a.json")));
        Assert.False(Directory.Exists(old));
        Directory.CreateDirectory(old);
        AppData.MoveOldCache(old, cache); // the new cache wins; the old folder is left alone
        Assert.True(Directory.Exists(old));
        Directory.Delete(root, recursive: true);
    }
}
