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

    [Fact]
    public async Task TheCurrentEntrysErrorStillArrivesAfterReplace()
    {
        if (Environment.GetEnvironmentVariable("CORAL_MPV_SMOKE") != "1") return;
        using var engine = new MpvEngine();
        var missing = new Uri(Path.Combine(Path.GetTempPath(), $"coral-missing-{Guid.NewGuid()}.flac"));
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
