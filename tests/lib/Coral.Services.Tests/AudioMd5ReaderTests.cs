using System.Diagnostics;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>A slow or dead drive never holds up the server while it reads an audio MD5.</summary>
public sealed class AudioMd5ReaderTests : IDisposable
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    /// <summary>Set when the slow drive answers.</summary>
    private readonly ManualResetEventSlim _drive = new();

    // No Dispose of the event: a read may still wait on it.
    public void Dispose() => _drive.Set();

    private string? Slow(string path)
    {
        if (path == "slow") _drive.Wait();
        return path;
    }

    [Fact]
    public async Task GivesWhatItRead() => Assert.Equal("fast", await new AudioMd5Reader(Slow, Long, 1).Read("fast"));

    [Fact]
    public async Task ReadsOutsideTheThreadPool()
    {
        var pool = true;
        await new AudioMd5Reader(_ => { pool = Thread.CurrentThread.IsThreadPoolThread; return null; }, Long, 1).Read("x");
        Assert.False(pool);
    }

    [Fact]
    public async Task SlowDrive_IsNullAfterTheLimit()
    {
        var watch = Stopwatch.StartNew();
        Assert.Null(await new AudioMd5Reader(Slow, Short, 1).Read("slow"));
        // Well under the time the drive takes (for ever)
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }

    [Fact]
    public async Task SlowDrive_TakesNoMoreThanItsPlaces_AndTheyComeBack()
    {
        var started = 0;
        var reader = new AudioMd5Reader(path => { Interlocked.Increment(ref started); return Slow(path); }, Short, 2);

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => reader.Read("slow")));
        Assert.All(answers, Assert.Null);
        Assert.Equal(2, started);

        _drive.Set();
        // The two reads end a moment after the drive answers.
        string? md5 = null;
        for (var i = 0; i < 50 && md5 == null; i++) md5 = await reader.Read("fast");
        Assert.Equal("fast", md5);
    }

    [Fact]
    public async Task ClosedRequest_StopsWaiting()
    {
        using var closed = new CancellationTokenSource();
        var reading = new AudioMd5Reader(Slow, Long, 1).Read("slow", closed.Token);
        await closed.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }
}
