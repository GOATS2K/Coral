using System.IO.Pipes;
using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

[CollectionDefinition(nameof(BusyThreadPool), DisableParallelization = true)]
public class BusyThreadPool;

/// <summary>
/// The pipe is open when Listen returns, even when no thread pool thread is free to start the loop. These tests hold
/// every pool thread, so they run alone.
/// </summary>
[Collection(nameof(BusyThreadPool))]
public class SingleInstanceBusyPoolTests
{
    [Fact]
    public void ALaunchRightAfterListenConnectsWhileThePoolIsBusy()
    {
        var name = $"t{Guid.NewGuid():N}";
        using var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        var asked = new ManualResetEventSlim();
        using var client = new NamedPipeClientStream(".", Scoped(name), PipeDirection.InOut);

        using (HoldThreadPool())
        {
            first.Listen(asked.Set);
            client.Connect(2000); // as long as SignalExisting waits
        }

        // With the pool back, the loop picks up the waiting launch and answers it.
        client.WriteByte(1);
        client.Flush();
        Assert.Equal(1, client.ReadByte());
        Assert.True(asked.IsSet);
    }

    [Fact]
    public void ALaunchWaitingWhileAnotherIsAnsweredGetsItsAnswerToo()
    {
        var name = $"t{Guid.NewGuid():N}";
        using var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        var asked = 0;
        using var one = new NamedPipeClientStream(".", Scoped(name), PipeDirection.InOut);
        using var two = new NamedPipeClientStream(".", Scoped(name), PipeDirection.InOut);

        using (HoldThreadPool())
        {
            first.Listen(() => Interlocked.Increment(ref asked));
            one.Connect(2000);
        }
        two.Connect(2000);

        foreach (var client in new[] { one, two })
        {
            client.WriteByte(1);
            client.Flush();
            Assert.Equal(1, client.ReadByte());
        }
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task DisposeClosesAPipeNobodyConnectedTo()
    {
        var name = $"t{Guid.NewGuid():N}";
        var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        using (HoldThreadPool())
        {
            first.Listen(() => { });
            first.Dispose(); // before the loop got a thread
        }
        await first.Served.WaitAsync(TimeSpan.FromSeconds(5));
        using var client = new NamedPipeClientStream(".", Scoped(name), PipeDirection.InOut);
        Assert.Throws<TimeoutException>(() => client.Connect(200));
    }

    [Fact]
    public async Task AfterDisposeThePipeNameIsFreeAgain()
    {
        var name = $"t{Guid.NewGuid():N}";
        var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        first.Listen(() => { });
        Assert.True(SingleInstance.SignalExisting(name)); // the loop is running, with its next pipe open
        first.Dispose();
        await first.Served.WaitAsync(TimeSpan.FromSeconds(5));

        // Only the first instance of a name opens with FirstPipeInstance and a limit of one.
        using var mine = new NamedPipeServerStream(Scoped(name), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance);
    }

    [Fact]
    public void DisposeBeforeListenOpensNoPipe()
    {
        var name = $"t{Guid.NewGuid():N}";
        var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        first.Dispose();
        first.Listen(() => { });
        Assert.True(first.Served.IsCompleted);
        using var mine = new NamedPipeServerStream(Scoped(name), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance);
    }

    private static string Scoped(string name) =>
        (string)typeof(SingleInstance).GetMethod("Scoped", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [name])!;

    /// <summary>
    /// Caps the pool at its current size and queues one more blocker than it has threads, all before the code under
    /// test queues anything. The global queue is first in, first out, so later work waits until this is disposed.
    /// </summary>
    private static IDisposable HoldThreadPool()
    {
        ThreadPool.GetMinThreads(out var minWorkers, out _);
        ThreadPool.GetMaxThreads(out var maxWorkers, out var maxIo);
        var size = Math.Max(minWorkers, ThreadPool.ThreadCount);
        Assert.True(ThreadPool.SetMaxThreads(size, maxIo));
        var gate = new ManualResetEventSlim();
        for (var i = 0; i <= size; i++)
            ThreadPool.UnsafeQueueUserWorkItem(_ => gate.Wait(), null);
        return new Release(() =>
        {
            gate.Set();
            ThreadPool.SetMaxThreads(maxWorkers, maxIo);
        });
    }

    private sealed class Release(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
}
