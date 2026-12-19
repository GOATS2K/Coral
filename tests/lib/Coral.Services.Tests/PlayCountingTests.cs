using Coral.Database.Models;
using Xunit;

namespace Coral.Services.Tests;

public class PlayCountingTests
{
    public static TheoryData<int?, int, bool> Cases => new()
    {
        // A short track: half of it
        { 99, 200, false },
        { 100, 200, true },
        { 101, 200, true },
        // An odd length: half rounded up
        { 134, 269, false },
        { 135, 269, true },
        // A long track: 4 minutes
        { 239, 600, false },
        { 240, 600, true },
        { 241, 600, true },
        // Exactly 8 minutes: both limits meet
        { 239, 480, false },
        { 240, 480, true },
        // More than the track (seeked back)
        { 500, 200, true },
        // Logged with an id, nothing heard yet
        { 0, 200, false },
        // A track with no known length counts at once
        { 0, 0, true },
        // No listened time (older apps, old rows) counts
        { null, 200, true },
        { null, 600, true },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Counts_FollowsTheRule(int? listened, int duration, bool counts)
    {
        Assert.Equal(counts, PlayCounting.Counts(listened, duration));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void CountedExpression_AgreesWithCounts(int? listened, int duration, bool counts)
    {
        var play = new TrackPlay { ListenedSeconds = listened, Track = new Track { DurationInSeconds = duration } };

        Assert.Equal(counts, PlayCounting.Counted.Compile()(play));
    }

    [Theory]
    [InlineData(200, 100)]
    [InlineData(269, 135)]
    [InlineData(480, 240)]
    [InlineData(600, 240)]
    [InlineData(0, 0)]
    public void Threshold_IsHalfTheTrackAtMostFourMinutes(int duration, int threshold)
    {
        Assert.Equal(threshold, PlayCounting.Threshold(duration));
    }
}
