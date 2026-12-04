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
}
