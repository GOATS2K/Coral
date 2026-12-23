using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>
/// Quitting during a scan: the server's stop frees the models, and a model call that was still running then read freed
/// memory and took the process down. In a child process, as the crash can't be caught.
/// </summary>
public class StopWhileAnalysingTests
{
    [Fact]
    public async Task TheRunningModelEndsFirst_AndTheTracksAreAnalysedNextTime()
    {
        var stopped = await Runner.StopWhileAnalysing(TestFolders.New("analysing"));

        Assert.InRange(stopped.Seconds, 0, 5);
        Assert.Equal(0, stopped.Failed);
        Assert.Equal(0, stopped.Stored);
    }
}
