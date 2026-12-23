using Xunit;
using Xunit.Abstractions;

namespace Coral.Api.EmbeddedTests;

/// <summary>
/// Quitting during a scan. It went on until the server's 10 s were over, and the process then ended in the middle of it.
/// In a child process: Coral opens one data folder per process.
/// </summary>
public class StopWhileScanningTests(ITestOutputHelper output)
{
    private const int All = StopWhileScanning.Albums * StopWhileScanning.TracksPerAlbum;

    [Fact]
    public async Task AScanStopsAtOnce_LeavesWholeTracks_AndTheNextOneDoesTheRest()
    {
        var results = await Runner.StopWhileScanning(TestFolders.New("scanning"));
        foreach (var r in results) output.WriteLine(r.ToString());

        var stopped = results[..3];
        Assert.All(stopped, s =>
        {
            Assert.InRange(s.Seconds, 0, 2);
            Assert.Equal(0, s.Unfinished);
            // Its LastScan didn't move, so the next start scans again
            Assert.False(s.Finished);
        });
        // What one scan saved, the next one kept
        Assert.Equal(stopped.Select(s => s.Tracks).Order(), stopped.Select(s => s.Tracks));

        Assert.All(results[3..], s =>
        {
            Assert.Equal(new ScannedLibrary(s.Seconds, All, StopWhileScanning.Albums, 0, true), s);
        });
    }

    [Fact]
    public async Task AFileThatNeverAnswersDoesntHoldUpTheStop()
    {
        if (!OperatingSystem.IsLinux()) return; // needs named pipes in a folder, and /proc

        var stopped = Assert.Single(await Runner.StopAtADeadFile(TestFolders.New("dead-file")));
        output.WriteLine(stopped.ToString());
        Assert.InRange(stopped.Seconds, 0, 2);
        Assert.Equal(0, stopped.Unfinished);
    }
}
