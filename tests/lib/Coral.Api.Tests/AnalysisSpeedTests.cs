using Coral.Api.Workers;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>The time left for sound analysis, from the speed of the last 10 minutes.</summary>
public class AnalysisSpeedTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
    private readonly AnalysisSpeed _speed;

    public AnalysisSpeedTests() => _speed = new AnalysisSpeed(_time);

    /// <summary>One track every <paramref name="every"/>, the first one now.</summary>
    private void Finish(int tracks, TimeSpan every)
    {
        for (var i = 0; i < tracks; i++)
        {
            if (i > 0) _time.Advance(every);
            _speed.Finished();
        }
    }

    [Fact]
    public void NothingBeforeAnyTrack() => Assert.Null(_speed.SecondsLeft(3000));

    [Fact]
    public void NothingBeforeTenTracks()
    {
        Finish(9, TimeSpan.FromSeconds(30));
        Assert.Null(_speed.SecondsLeft(3000));
    }

    [Fact]
    public void NothingBeforeTwoMinutes()
    {
        Finish(40, TimeSpan.FromSeconds(3));
        Assert.Null(_speed.SecondsLeft(3000));
    }

    [Fact]
    public void OneTrackEveryThreeSeconds()
    {
        Finish(60, TimeSpan.FromSeconds(3));
        Assert.Equal(9000, _speed.SecondsLeft(3000));
    }

    [Fact]
    public void NothingWhenNoTrackRemains()
    {
        Finish(60, TimeSpan.FromSeconds(3));
        Assert.Null(_speed.SecondsLeft(0));
    }

    [Fact]
    public void TracksOlderThanTenMinutesDropOut()
    {
        Finish(200, TimeSpan.FromSeconds(6));
        Assert.Equal(6000, _speed.SecondsLeft(1000));
        // Twice as fast from now on: after 10 minutes only the fast tracks count.
        _time.Advance(TimeSpan.FromSeconds(3));
        Finish(201, TimeSpan.FromSeconds(3));
        Assert.Equal(3000, _speed.SecondsLeft(1000));
    }

    [Fact]
    public void ARunThatDrainsAndRefillsKeepsItsWindow()
    {
        // As in a first scan: 50 tracks a batch, 1 every 2 s, then 30 s waiting for the next batch.
        for (var batch = 0; batch < 4; batch++)
        {
            if (batch > 0) _time.Advance(TimeSpan.FromSeconds(30));
            Finish(50, TimeSpan.FromSeconds(2));
        }
        // 199 gaps over 4 × 98 s + 3 × 30 s = 482 s: the waits count in the speed.
        Assert.Equal((int)Math.Round(1000 * 482.0 / 199), _speed.SecondsLeft(1000));
    }

    [Fact]
    public void AGapOfMoreThanTwoMinutesStartsANewWindow()
    {
        Finish(60, TimeSpan.FromSeconds(10));
        _time.Advance(TimeSpan.FromMinutes(3));
        Finish(9, TimeSpan.FromSeconds(2));
        Assert.Null(_speed.SecondsLeft(1000));
        _time.Advance(TimeSpan.FromSeconds(2));
        Finish(100, TimeSpan.FromSeconds(2));
        Assert.Equal(2000, _speed.SecondsLeft(1000));
    }

    [Fact]
    public void AStallGivesNothing()
    {
        Finish(60, TimeSpan.FromSeconds(3));
        _time.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        Assert.Null(_speed.SecondsLeft(3000));
    }

    [Fact]
    public async Task TracksFinishedAtOnceAreAllCounted()
    {
        // 8 analyses at once, 100 tracks each, all at the same moment: 800 times in the window.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 100; i++) _speed.Finished();
        })));
        _time.Advance(TimeSpan.FromMinutes(2));
        _speed.Finished();
        // 800 gaps over 120 s.
        Assert.Equal((int)Math.Round(8000 * 120.0 / 800), _speed.SecondsLeft(8000));
    }
}
