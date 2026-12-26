using Coral.Services.Mixes;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>From a search's scores to the lines of a tracklist. Every step is 15 s after the one before and 20 s long.</summary>
public class TracklistBuilderTests
{
    private static readonly TuneInfo[] Library =
    [
        new(Id(0), "Odd Lantern", "Slow Harbour"), new(Id(1), "Vesper Loop", "Tin Roof Rain"), new(Id(2), "Mira Holt", "Leave the Light"),
        new(Id(3), "Vesper Loop", "Tin Roof Rain (Mixed)"), new(Id(4), "Vesper Loop", "Tin Roof Rain (North Quay Remix)"),
        new(Id(5), "Hollow Fen", "Tin Roof Rain"), new(Id(6), "Vesper Loop", "Tin Roof Rain (VIP)"),
        ..Enumerable.Range(7, 13).Select(i => new TuneInfo(Id(i), "Tallow", $"Dub {i}")),
    ];

    private static Guid Id(int i) => new(i + 1, 0, 0, new byte[8]);

    /// <summary>A track's score in a step. Its position moves on with the mix from <paramref name="Offset"/>.</summary>
    private sealed record Hit(int Track, float Score, float Offset = 0);

    private static MixResult Result(MixSegment[] segments, params Hit[][] steps) => new(steps.Length * 15 + 5, segments,
        steps.Select((hits, k) => new StepScores(k, k * 15, k * 15 + 20, hits.OrderByDescending(h => h.Score)
            .Select(h => new TrackScore(h.Track, h.Score, 1, false, h.Offset + k * 15)).ToList())).ToList(),
        Library.Select(t => t.Id).ToList(), new MixTimes(default, default, default, default));

    private static MixSegment Named(int first, int last, params Hit[] tracks) => new(first * 15, last * 15 + 20,
        tracks.Select(t => new MixCandidate(Id(t.Track), t.Score, 1, false, t.Offset + first * 15)).ToList());

    private static Hit[][] Repeat(int count, params Hit[] step) => Enumerable.Repeat(step, count).ToArray();
    private static readonly Hit[] Nothing = [new(19, 0.90f), new(18, 0.80f)];

    private static IReadOnlyList<FoundTune> Build(MixResult result) => TracklistBuilder.Build(result, Library.ToDictionary(t => t.Id));

    private static string Text(IReadOnlyList<FoundTune> tunes) => string.Join("; ", tunes.Select(t =>
        $"{t.Start}-{t.End} {(t.Track == null ? "ID" : t.Track.Title)}{(t.Maybe ? "?" : "")}"));

    [Fact]
    public void AShortGap_BelongsToTheTuneBefore_AndTheListStartsAtZero()
    {
        // Named from 15 s; then one step between two tunes: 10 s that no window hears alone
        var steps = Repeat(1, Nothing).Concat(Repeat(4, new Hit(0, 0.99f))).Concat(Repeat(1, Nothing)).Concat(Repeat(4, new Hit(2, 0.99f))).ToArray();
        Assert.Equal("0-90 Slow Harbour; 90-155 Leave the Light",
            Text(Build(Result([Named(1, 4, new Hit(0, 0.99f)), Named(6, 9, new Hit(2, 0.99f))], steps))));
    }

    [Theory]
    [InlineData(2, "0-65 Slow Harbour; 65-", false)] // 25 s
    [InlineData(3, "0-50 Slow Harbour; 50-90 ID; 90-", true)] // 40 s
    public void AnUnknownPart_From30Seconds_IsALineOfItsOwn(int unknownSteps, string start, bool line)
    {
        var known = line ? 3 : 2;
        var steps = Repeat(known, new Hit(0, 0.99f)).Concat(Repeat(unknownSteps, Nothing)).Concat(Repeat(3, new Hit(2, 0.99f))).ToArray();
        var second = known + unknownSteps;
        var text = Text(Build(Result([Named(0, known - 1, new Hit(0, 0.99f)), Named(second, second + 2, new Hit(2, 0.99f))], steps)));
        Assert.Equal(line ? start + "140 Leave the Light" : $"0-{second * 15} Slow Harbour; {second * 15}-110 Leave the Light", text);
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public void TheLimit_Is30Seconds(int seconds, bool line)
    {
        // The end of the mix cuts the unknown part to the second
        var result = Result([Named(0, 2, new Hit(0, 0.99f))], Repeat(3, new Hit(0, 0.99f))) with { DurationSeconds = 50 + seconds };
        Assert.Equal(line ? 2 : 1, Build(result).Count);
    }

    [Theory]
    [InlineData(0.97f, 0, "0-95 Slow Harbour")]
    [InlineData(0.96f, 0, "0-50 Slow Harbour; 50-95 ID")] // an unknown tune over its end
    [InlineData(0.97f, 40, "0-50 Slow Harbour; 50-95 ID")] // not where it would be by then
    public void ATune_PlaysOnThroughABlend_WhenItIsHeardAgain(float score, float offset, string text)
    {
        // Another title is first, so the tune's own is not close enough to grow over the steps
        Hit[] blend = [new(17, 0.99f), new(0, score, offset)];
        var steps = Repeat(3, new Hit(0, 0.99f)).Concat([Nothing, Nothing, blend]).ToArray();
        Assert.Equal(text, Text(Build(Result([Named(0, 2, new Hit(0, 0.99f))], steps))));
    }

    [Fact]
    public void ANamedPart_GrowsWhileItsTitleIsClose_SoALateTuneStartsEarlier()
    {
        Hit[] late = [new(2, 0.95f), new(0, 0.948f)];
        var steps = Repeat(3, new Hit(0, 0.99f)).Concat(Repeat(2, Nothing)).Concat(Repeat(2, late)).Concat(Repeat(3, new Hit(2, 0.99f))).ToArray();
        Assert.Equal("0-75 Slow Harbour; 75-155 Leave the Light",
            Text(Build(Result([Named(0, 2, new Hit(0, 0.99f)), Named(7, 9, new Hit(2, 0.99f))], steps))));
    }

    [Fact]
    public void TheOriginal_TakesThePlaceOfTheMixedEdition()
    {
        Hit[] both = [new(3, 0.99f, 5), new(1, 0.988f, 60)];
        Assert.Equal("Tin Roof Rain", Assert.Single(Build(Result([Named(0, 2, both)], Repeat(3, both)))).Track!.Title);
    }

    [Fact]
    public void TheOriginal_AlsoAtALowerScore_WhenItsPositionMovesOn()
    {
        Hit[] both = [new(3, 0.99f), new(1, 0.97f, 60)];
        Assert.Equal("Tin Roof Rain", Assert.Single(Build(Result([Named(0, 2, both)], Repeat(3, both)))).Track!.Title);
    }

    [Theory]
    [InlineData(4)] // a remix
    [InlineData(5)] // the same title by another artist
    [InlineData(6)] // a VIP
    public void AnotherRecording_NeverTakesThePlaceOfTheMixedEdition(int other)
    {
        Hit[] both = [new(3, 0.99f), new(other, 0.989f)];
        Assert.Equal("Tin Roof Rain (Mixed)", Assert.Single(Build(Result([Named(0, 2, both)], Repeat(3, both)))).Track!.Title);
    }

    [Fact]
    public void ARemixThatIsFirst_StaysTheRemix()
    {
        Hit[] both = [new(4, 0.99f), new(1, 0.989f)];
        Assert.Equal("Tin Roof Rain (North Quay Remix)", Assert.Single(Build(Result([Named(0, 2, both)], Repeat(3, both)))).Track!.Title);
    }

    [Fact]
    public void TwoPartsOfOneRecording_AreOneLine_WhenThePositionMovesOn()
    {
        var steps = Repeat(3, new Hit(3, 0.99f)).Concat(Repeat(4, new Hit(19, 0.90f), new Hit(1, 0.5f), new Hit(3, 0.5f)))
            .Concat(Repeat(3, new Hit(1, 0.99f), new Hit(3, 0.98f))).ToArray();
        var line = Assert.Single(Build(Result([Named(0, 2, new Hit(3, 0.99f)), Named(7, 9, new Hit(1, 0.99f))], steps)));
        Assert.Equal((0, 155, "Tin Roof Rain"), (line.Start, line.End, line.Track!.Title));
    }

    [Theory]
    [InlineData(0, "0-95 Tin Roof Rain")]
    [InlineData(2, "0-125 Tin Roof Rain")] // 25 s between them
    [InlineData(3, "0-50 Tin Roof Rain; 50-90 ID; 90-140 Tin Roof Rain")] // 40 s
    public void ATuneThatStartsAgain_IsOneLine_WhenItIsBackToBack(int unknownSteps, string text)
    {
        var again = 3 + unknownSteps;
        var steps = Repeat(3, new Hit(1, 0.99f)).Concat(Repeat(unknownSteps, Nothing)).Concat(Repeat(3, new Hit(1, 0.99f, -45))).ToArray();
        Assert.Equal(text, Text(Build(Result([Named(0, 2, new Hit(1, 0.99f)), Named(again, again + 2, new Hit(1, 0.99f, -45))], steps))));
    }

    [Fact]
    public void ARemixAfterTheOriginal_IsItsOwnLine()
    {
        var steps = Repeat(3, new Hit(1, 0.99f)).Concat(Repeat(3, new Hit(4, 0.99f), new Hit(1, 0.9f))).ToArray();
        Assert.Equal(2, Build(Result([Named(0, 2, new Hit(1, 0.99f)), Named(3, 5, new Hit(4, 0.99f))], steps)).Count);
    }

    [Theory]
    [InlineData(3, 0.96f, true)]
    [InlineData(2, 0.96f, false)]
    [InlineData(3, 0.959f, false)]
    public void Maybe_NeedsThreeSteps_AndAScoreOf096(int steps, float score, bool maybe)
    {
        var tune = Repeat(steps, new Hit(7, score), new Hit(19, 0.9f));
        var lines = Build(Result([], [.. Repeat(5, Nothing), .. tune, .. Repeat(5, Nothing)]));
        Assert.Equal(maybe ? "0-75 ID; 75-125 Dub 7?; 125-200 ID" : $"0-{(10 + steps) * 15 + 5} ID", Text(lines));
    }

    [Fact]
    public void Maybe_NeedsItsStepsToCover30Seconds()
    {
        // Close in steps 5, 9 and 13: three steps, but no two together, so no line of 30 s
        Hit[][] steps = [.. Repeat(5, Nothing), [new(7, 0.97f)], .. Repeat(3, Nothing), [new(7, 0.97f)], .. Repeat(3, Nothing), [new(7, 0.97f)], .. Repeat(5, Nothing)];
        Assert.Equal("0-290 ID", Text(Build(Result([], steps))));
    }

    [Fact]
    public void Maybe_IsNeverANeighboursTitle()
    {
        // The last tune's title comes back in the unknown part, but never next to it: a second name for the same tune
        var steps = Repeat(3, new Hit(0, 0.99f)).Concat(Repeat(2, Nothing)).Concat(Repeat(4, new Hit(0, 0.97f))).Concat(Repeat(2, Nothing)).ToArray();
        Assert.DoesNotContain(Build(Result([Named(0, 2, new Hit(0, 0.99f))], steps)), t => t.Maybe);
    }

    [Fact]
    public void AMixWithNoKnownTune_IsOneUnknownLine() =>
        Assert.Equal("0-155 ID", Text(Build(Result([], Repeat(10, Nothing)))));

    [Fact]
    public void Matches_AreTheCloseTitles_BestFirst_WithoutNeighboursAndSecondEditions()
    {
        Hit[][] steps =
        [
            .. Repeat(3, new Hit(0, 0.99f)), .. Repeat(4, Nothing),
            [new(1, 0.970f), new(3, 0.970f), new(7, 0.968f), new(0, 0.968f)],
            [new(1, 0.970f), new(8, 0.969f), new(7, 0.968f)],
            [new(1, 0.970f), new(9, 0.964f)], // 0.006 behind
            [new(10, 0.955f), new(1, 0.955f)], // under 0.96
            .. Repeat(4, Nothing),
        ];
        var maybe = Assert.Single(Build(Result([Named(0, 2, new Hit(0, 0.99f))], steps)), t => t.Maybe);
        Assert.Equal([Id(1), Id(7), Id(8)], maybe.Matches);
    }

    [Fact]
    public void Matches_AreTenAtMost()
    {
        var all = Enumerable.Range(7, 13).Select(i => new Hit(i, 0.97f)).ToArray();
        Assert.Equal(TracklistBuilder.MaxMatches, Assert.Single(Build(Result([], Repeat(4, all)))).Matches.Count);
    }

    [Theory]
    [InlineData(3, "0-75 ID; 75-140 Dub 7?; 140-215 ID")]
    [InlineData(4, "0-75 ID; 75-140 ID; 140-215 ID")]
    public void Maybe_HasThreeMatchesAtMost_WithMoreItIsIdId_AndKeepsThem(int matches, string text)
    {
        var close = Enumerable.Range(7, matches).Select(i => new Hit(i, 0.970f - i * 0.0001f)).ToArray();
        var lines = Build(Result([], [.. Repeat(5, Nothing), .. Repeat(4, close), .. Repeat(5, Nothing)]));
        Assert.Equal(text, Text(lines));
        Assert.Equal(Enumerable.Range(7, matches).Select(Id), lines[1].Matches);
    }

    [Theory]
    [InlineData(2, "0-80 Dub 7?")]
    [InlineData(1, "0-80 ID")] // first in every step, but only once clearly
    public void Maybe_WithManyMatches_NeedsAClearLeadInTwoSteps(int clear, string text)
    {
        Hit[] ahead = [new(7, 0.98f), new(8, 0.965f)];
        Hit[] near = [new(7, 0.970f), ..Enumerable.Range(8, 5).Select(i => new Hit(i, 0.969f))];
        var lines = Build(Result([], [.. Repeat(clear, ahead), .. Repeat(5 - clear, near)]));
        Assert.Equal(text, Text(lines));
        Assert.Equal(6, lines[0].Matches.Count);
    }

    [Theory]
    [InlineData("Tin Roof Rain (Mixed)", "tin roof rain")]
    [InlineData("Tin Roof Rain [Mixed]", "tin roof rain")]
    [InlineData("Tin Roof Rain (VIP)", "tin roof rain (vip)")]
    [InlineData("Tin Roof Rain (North Quay Remix) [Mixed]", "tin roof rain (north quay remix)")]
    public void RecordingKey_DropsOnlyMixed(string title, string key) => Assert.Equal(key, TracklistBuilder.RecordingKey(title));
}
