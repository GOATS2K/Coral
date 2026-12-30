using Xunit;

namespace Coral.Services.Tests;

/// <summary>QA (task 466): new tracks show in the Tracks list as soon as a scan has saved them.</summary>
public class TrackListCacheTests
{
    private static readonly List<TrackListKey> Old = [new(Guid.NewGuid(), "Old", "Album", "Artist", ["Artist"], default)];

    [Fact]
    public void KeptKeys_AreUsedUntilCleared()
    {
        var cache = new TrackListCache();
        cache.Keep(Old, cache.Version);
        Assert.Same(Old, cache.Keys);

        cache.Clear();

        Assert.Null(cache.Keys);
    }

    [Fact]
    public void KeysLoadedBeforeAClear_AreNotUsedAfterIt()
    {
        var cache = new TrackListCache();
        var version = cache.Version; // a request starts to load the keys
        cache.Clear();               // a scan saves its tracks
        cache.Keep(Old, version);    // the request ends with the keys from before

        Assert.Null(cache.Keys);
    }
}
