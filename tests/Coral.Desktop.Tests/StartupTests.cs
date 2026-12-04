using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Xunit;

namespace Coral.Desktop.Tests;

public class StartupTests
{
    [Fact]
    public void WithoutLibmpvTheAppStartsWithNoAudioAndLogsWhy()
    {
        var dir = Directory.CreateTempSubdirectory("coral-crashlog");
        var before = CrashLog.Path;
        CrashLog.Path = Path.Combine(dir.FullName, "crash.log");
        try
        {
            var engine = App.CreateEngine(() => throw new DllNotFoundException("libmpv wasn’t found."));
            Assert.IsType<NoAudioEngine>(engine);
            engine.Replace(new Uri("https://example.invalid/a.flac")); // plays nothing, throws nothing
            engine.Dispose();
            var log = File.ReadAllText(CrashLog.Path);
            Assert.Contains("audio engine unavailable", log);
            Assert.Contains("libmpv wasn’t found.", log);
        }
        finally
        {
            CrashLog.Path = before;
            dir.Delete(true);
        }
    }
}
