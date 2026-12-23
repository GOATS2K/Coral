using Coral.Services.Mixes;
using Xunit;

namespace Coral.Services.Tests;

public class MixNamerTests
{
    private static readonly Guid[] Ids = Enumerable.Range(0, 10).Select(i => new Guid(i + 1, 0, 0, new byte[8])).ToArray();

    /// <summary>One step: track scores, best first. The position moves on 15 s a step unless given.</summary>
    private sealed record Score(int Track, float Value);

    private sealed record S(params Score[] Scores)
    {
        public float? Position { get; init; }
    }

    private static List<StepScores> Steps(params S[] steps) => steps.Select((s, k) => new StepScores(k, k * 15.0, k * 15.0 + 20,
        s.Scores.Select(x => new TrackScore(x.Track, x.Value, 1f, false, s.Position ?? 30 + 15f * k)).ToList())).ToList();

    /// <summary>Every track has its own title, but 7 and 8 are editions of 1.</summary>
    private static readonly string[] Titles = Enumerable.Range(0, 10)
        .Select(i => MixNamer.TitleKey(i switch { 7 => "Tune 1 (Radio Edit)", 8 => "TUNE 1 [2004 Remaster]", _ => $"Tune {i}" }))
        .ToArray();

    private static IReadOnlyList<MixSegment> Name(params S[] steps) => MixNamer.Name(Steps(steps), Ids, Titles, 15 * steps.Length + 5);

    private static MixSegment[] Known(IReadOnlyList<MixSegment> segments) => segments.Where(s => s.Known).ToArray();

    [Fact]
    public void ThreeSteps_At0Point985_WithALeadOf0Point015_AreNamed()
    {
        var segments = Name(new S(new(1, 0.986f), new(2, 0.97f)), new S(new(1, 0.99f), new(2, 0.97f)), new S(new(1, 0.986f), new(2, 0.97f)));
        var named = Assert.Single(Known(segments));
        Assert.Equal(Ids[1], named.Candidates.Single().TrackId);
        Assert.Equal((0, 50), (named.Start, named.End));
    }

    [Fact]
    public void ThreeSteps_At0Point97_WithALeadOf0Point03_AreNamed()
    {
        var segments = Name(new S(new(1, 0.975f), new(2, 0.94f)), new S(new(1, 0.972f), new(2, 0.94f)), new S(new(1, 0.971f), new(2, 0.94f)));
        Assert.Single(Known(segments));
    }

    [Fact]
    public void TwoSteps_AreNotEnough()
    {
        var segments = Name(new S(new(1, 0.995f), new(2, 0.9f)), new S(new(1, 0.995f), new(2, 0.9f)), new S(new(3, 0.995f), new(2, 0.9f)));
        Assert.Empty(Known(segments));
    }

    [Fact]
    public void ASmallLead_IsUnknown()
    {
        // 0.985 needs a lead of 0.015; 0.98 needs 0.03 at 0.97
        Assert.Empty(Known(Name(new S(new(1, 0.986f), new(2, 0.975f)), new S(new(1, 0.986f), new(2, 0.975f)), new S(new(1, 0.986f), new(2, 0.975f)))));
        Assert.Empty(Known(Name(new S(new(1, 0.98f), new(2, 0.955f)), new S(new(1, 0.98f), new(2, 0.955f)), new S(new(1, 0.98f), new(2, 0.955f)))));
    }

    [Fact]
    public void FourSteps_At0Point99_WithAnyLead_AreNamed_WhenThePositionMovesOn()
    {
        var steps = Enumerable.Range(0, 4).Select(_ => new S(new(1, 0.992f), new(2, 0.985f))).ToArray();
        Assert.Single(Known(Name(steps)));
    }

    [Fact]
    public void FourSteps_At0Point99_AreUnknown_WhenThePositionStandsStill()
    {
        // A part with little harmony matches anywhere: the best position stays put while the mix moves on
        var steps = Enumerable.Range(0, 4).Select(_ => new S(new(1, 0.992f), new(2, 0.985f)) { Position = 100 }).ToArray();
        Assert.Empty(Known(Name(steps)));
    }

    [Fact]
    public void ThreeSteps_At0Point99_WithASmallLead_AreUnknown()
    {
        var steps = Enumerable.Range(0, 3).Select(_ => new S(new(1, 0.995f), new(2, 0.988f))).ToArray();
        Assert.Empty(Known(Name(steps)));
    }

    [Fact]
    public void TitlesWithin0Point005_AreCandidatesTogether_WithTheGroupsLead()
    {
        // The same tune on an album and a compilation: 1 and 4 are within 0.005, and the lead is over 2
        var segments = Name(new S(new(1, 0.99f), new(4, 0.988f), new(2, 0.97f)), new S(new(4, 0.991f), new(1, 0.99f), new(2, 0.97f)),
            new S(new(1, 0.99f), new(4, 0.987f), new(2, 0.97f)));
        var named = Assert.Single(Known(segments));
        Assert.Equal(new[] { Ids[4], Ids[1] }, named.Candidates.Select(c => c.TrackId));
    }

    [Fact]
    public void AnotherEditionOfTheSameTune_IsNoRival()
    {
        // From a real mix: the album edition 0.01 below the single, the next other title far below
        var step = new S(new(1, 0.993f), new(7, 0.983f), new(2, 0.92f));
        var named = Assert.Single(Known(Name(step, step, step)));
        Assert.Equal(new[] { Ids[1], Ids[7] }, named.Candidates.Select(c => c.TrackId));
    }

    [Fact]
    public void Editions_KeepTheRunGoing_WhenTheyTakeTurnsAtTheTop()
    {
        var segments = Known(Name(new S(new(1, 0.993f), new(8, 0.983f), new(2, 0.92f)), new S(new(8, 0.992f), new(1, 0.982f), new(2, 0.92f)),
            new S(new(1, 0.991f), new(8, 0.981f), new(2, 0.92f))));
        Assert.Single(segments);
    }

    [Fact]
    public void AnEditionOfTheTune_DoesNotHideAnotherTitleClose_Behind()
    {
        // 2 is another title 0.008 behind: the lead stays 0.008
        var step = new S(new(1, 0.993f), new(7, 0.988f), new(2, 0.985f));
        Assert.Empty(Known(Name(step, step, step)));
    }

    [Theory]
    [InlineData("Song (Radio Edit)", "song")]
    [InlineData("  Song [Remastered]  (Live) ", "song")]
    [InlineData("Song {Mix} Two", "song two")]
    [InlineData("(Intro)", "(intro)")]
    public void TheTitleKey_IsLowerCase_WithoutBrackets(string title, string key) =>
        Assert.Equal(key, MixNamer.TitleKey(title));

    [Fact]
    public void AChangeOfFirstTrack_EndsTheRun()
    {
        var segments = Name(new S(new(1, 0.99f), new(2, 0.9f)), new S(new(1, 0.99f), new(2, 0.9f)), new S(new(2, 0.99f), new(1, 0.9f)),
            new S(new(2, 0.99f), new(1, 0.9f)));
        Assert.Empty(Known(segments));
    }

    [Fact]
    public void AStepWithBothTunes_DoesNotJoinThem()
    {
        // Tune 1 plays, then both are within 0.005 with 1 first, then tune 2
        var a = new S(new(1, 0.995f), new(2, 0.95f));
        var both = new S(new(1, 0.994f), new(2, 0.99f), new(3, 0.9f));
        var b = new S(new(2, 0.999f), new(1, 0.95f));
        var segments = Known(Name(a, a, a, both, b, b, b));

        Assert.Equal(2, segments.Length);
        Assert.Equal(Ids[1], segments[0].Candidates.Single().TrackId);
        Assert.Equal((0, 65), (segments[0].Start, segments[0].End));
        Assert.Equal(Ids[2], segments[1].Candidates.Single().TrackId);
        Assert.Equal((60, 110), (segments[1].Start, segments[1].End));
    }

    [Fact]
    public void ARunStartsWhereTheNewTuneIsFirst()
    {
        // In the step with both, tune 2 is already first
        var a = new S(new(1, 0.995f), new(2, 0.95f));
        var both = new S(new(2, 0.994f), new(1, 0.99f), new(3, 0.9f));
        var b = new S(new(2, 0.999f), new(1, 0.95f));
        var segments = Known(Name(a, a, a, both, b, b, b));

        Assert.Equal(2, segments.Length);
        Assert.Equal(Ids[1], segments[0].Candidates.Single().TrackId);
        Assert.Equal((0, 50), (segments[0].Start, segments[0].End));
        Assert.Equal(Ids[2], segments[1].Candidates.Single().TrackId);
        Assert.Equal((45, 110), (segments[1].Start, segments[1].End));
    }

    [Fact]
    public void TwoTunes_GiveTwoSegments_AndUnknownBeforeBetweenAndAfter()
    {
        var weak = new S(new(5, 0.9f), new(6, 0.89f));
        var a = new S(new(1, 0.995f), new(2, 0.95f));
        var b = new S(new(2, 0.995f), new(1, 0.95f));
        var segments = Name(weak, a, a, a, weak, weak, b, b, b, weak);

        Assert.Equal([false, true, false, true, false], segments.Select(s => s.Known));
        Assert.Equal((0, 15), (segments[0].Start, segments[0].End));
        Assert.Equal((15, 65), (segments[1].Start, segments[1].End));
        Assert.Equal((65, 90), (segments[2].Start, segments[2].End));
        Assert.Equal((90, 140), (segments[3].Start, segments[3].End));
        Assert.Equal((140, 155), (segments[4].Start, segments[4].End));
    }

    [Fact]
    public void TheSameTrackAfterAShortGap_IsOneSegment()
    {
        var a = new S(new(1, 0.995f), new(2, 0.95f));
        var gap = new S(new(1, 0.95f), new(2, 0.945f));
        var segments = Known(Name(a, a, a, gap, a, a, a));
        var named = Assert.Single(segments);
        Assert.Equal((0, 110), (named.Start, named.End));
    }

    [Fact]
    public void NoSteps_IsOneUnknownSegment()
    {
        var segments = MixNamer.Name([], Ids, Titles, 12);
        var unknown = Assert.Single(segments);
        Assert.False(unknown.Known);
        Assert.Equal((0, 12), (unknown.Start, unknown.End));
    }
}
