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
            var started = new TaskCompletionSource();
            var run = engine.Run(_ => started.TrySetResult());
            // Its first event has come: the loop waits for more.
            if (i % 2 == 0) Assert.True(started.Task.Wait(TimeSpan.FromSeconds(5)), "no first event");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var dispose = Task.Run(engine.Dispose);
            Assert.True(dispose.Wait(TimeSpan.FromSeconds(5)), $"Dispose {i} hung");
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"Dispose {i} took {clock.Elapsed}");
            Assert.True(run.Wait(TimeSpan.FromSeconds(1)), "the events didn't end");
        }
    }

    /// <summary>What the player builds on: each entry's events in order, also when the next one can't be played.</summary>
    [Fact]
    public async Task PlaysOnAndSaysWhatHappenedInOrder()
    {
        if (Environment.GetEnvironmentVariable("CORAL_MPV_SMOKE") != "1") return;
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CORAL_MPV_AO"))) Environment.SetEnvironmentVariable("CORAL_MPV_AO", "null");
        var dir = TestTemp.Dir("coral-mpv");
        var replaced = new AudioEntry(new Uri(Path.Combine(dir.FullName, "gone.wav")));
        var one = Silence(dir, "one.wav", seconds: 5);
        var two = Silence(dir, "two.wav", seconds: 3);
        var missing = new AudioEntry(new Uri(Path.Combine(dir.FullName, "missing.wav")));
        var heard = new List<EngineEvent>();
        var first = new Dictionary<AudioEntry, double>();
        AudioEntry? now = null;
        using var engine = new MpvEngine();
        engine.Play(replaced);
        engine.Play(one, startAt: 2);
        engine.SetNext(two);
        await engine.Run(e =>
        {
            if (e is EngineEvent.Started started) now = started.Entry;
            if (e is EngineEvent.Position { Seconds: > 0 } position) first.TryAdd(now!, position.Seconds);
            if (e is EngineEvent.Started or EngineEvent.Loaded or EngineEvent.Ended or EngineEvent.Failed) heard.Add(e);
            if (e is EngineEvent.Started { Entry: var entry } && entry == two) engine.SetNext(missing);
            if (e is EngineEvent.Failed) engine.Dispose();
        }).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal([
            new EngineEvent.Started(one), new EngineEvent.Loaded(one), new EngineEvent.Ended(one),
            new EngineEvent.Started(two), new EngineEvent.Loaded(two), new EngineEvent.Ended(two),
            new EngineEvent.Started(missing), new EngineEvent.Failed(missing, "loading failed"),
        ], heard);
        Assert.InRange(first[one], 2, 4);
        Assert.InRange(first[two], 0, 2);
    }

    private static AudioEntry Silence(DirectoryInfo dir, string name, int seconds)
    {
        const int rate = 44100, frame = 4;
        var path = Path.Combine(dir.FullName, name);
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8);
        file.Write(36 + seconds * rate * frame);
        file.Write("WAVEfmt "u8);
        file.Write(16);
        file.Write((short)1);
        file.Write((short)2);
        file.Write(rate);
        file.Write(rate * frame);
        file.Write((short)frame);
        file.Write((short)16);
        file.Write("data"u8);
        file.Write(seconds * rate * frame);
        file.Write(new byte[seconds * rate * frame]);
        return new AudioEntry(new Uri(path));
    }
}
