using Coral.Services.RemoteControl;
using Xunit;

namespace Coral.Services.Tests.Tagging;

public class PlayingTracksTests
{
    [Fact]
    public void Update_SaysWhichTracksNoDeviceHasOpenAnyMore()
    {
        var playing = new PlayingTracks();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var freed = new List<Guid>();
        playing.Freed += ids => freed.AddRange(ids);

        playing.Update([a, b]);
        Assert.True(playing.IsPlaying(a));
        Assert.Empty(freed);

        playing.Update([b]);
        Assert.False(playing.IsPlaying(a));
        Assert.Equal([a], freed);
    }
}
