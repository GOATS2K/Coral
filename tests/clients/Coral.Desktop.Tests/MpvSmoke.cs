using Coral.Desktop.Playback;

namespace Coral.Desktop.Tests;

/// <summary>Opt-in (CORAL_MPV_SMOKE=1, needs libmpv): the engine initialises inside the test host and shuts down.</summary>
public class MpvSmoke
{
    [Fact]
    public void CreatesAndDisposes()
    {
        if (Environment.GetEnvironmentVariable("CORAL_MPV_SMOKE") != "1") return;
        using var engine = new MpvEngine();
        engine.SetVolume(10);
    }

    /// <summary>
    /// Quitting: the event loop waits inside mpv while the UI thread disposes the engine. Linux hung here every time, and
    /// macOS crashed.
    /// </summary>
    [Fact]
    public void DisposesWhileTheEventLoopWaits()
    {
        if (Environment.GetEnvironmentVariable("CORAL_MPV_SMOKE") != "1") return;
        for (var i = 0; i < 20; i++)
        {
            var engine = new MpvEngine();
            // Idle: every first event has been read, so the loop is waiting.
            if (i % 2 == 0) while (!(engine.Events.TryRead(out var e) && e is EngineEvent.Idle)) Thread.Yield();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var dispose = Task.Run(engine.Dispose);
            Assert.True(dispose.Wait(TimeSpan.FromSeconds(5)), $"Dispose {i} hung");
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"Dispose {i} took {clock.Elapsed}");
            Assert.True(engine.Events.Completion.IsCompleted || engine.Events.TryRead(out _), "the events didn't end");
        }
    }

    [Fact]
    public async Task TheCurrentEntrysErrorStillArrivesAfterReplace()
    {
        if (Environment.GetEnvironmentVariable("CORAL_MPV_SMOKE") != "1") return;
        using var engine = new MpvEngine();
        var missing = new Uri(Path.Combine(TestTemp.Root, $"coral-missing-{Guid.NewGuid()}.flac"));
        engine.Replace(missing);
        engine.Replace(missing); // the first entry is replaced: only the second one's error is news
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var errors = 0;
        try
        {
            await foreach (var e in engine.Events.ReadAllAsync(timeout.Token))
            {
                if (e is not EngineEvent.EndFile { Error: not null } end || engine.IsReplaced(end.Entry)) continue;
                errors++;
                timeout.CancelAfter(TimeSpan.FromSeconds(1)); // anything else from the replaced entry would come now
            }
        }
        catch (OperationCanceledException) { }
        Assert.Equal(1, errors);
    }
}
