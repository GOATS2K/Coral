using Coral.Database.Models;
using Coral.Services.Helpers;
using Xunit;

namespace Coral.Services.Tests;

public class MusicalKeysTests
{
    [Theory]
    // Note names, as Serato and Rekordbox write them
    [InlineData("Am", "8A")]
    [InlineData("C", "8B")]
    [InlineData("G#m", "1A")]
    [InlineData("Abm", "1A")]
    [InlineData("Ebm", "2A")]
    [InlineData("D#m", "2A")]
    [InlineData("Bbm", "3A")]
    [InlineData("F#", "2B")]
    [InlineData("Gb", "2B")]
    [InlineData("B", "1B")]
    [InlineData("Dm", "7A")]
    [InlineData("C#m", "12A")]
    [InlineData(" F# minor ", "11A")]
    [InlineData("E major", "12B")]
    [InlineData("Emin", "9A")]
    [InlineData("A♭m", "1A")]
    // Camelot
    [InlineData("8A", "8A")]
    [InlineData("08a", "8A")]
    [InlineData("12B", "12B")]
    // Open Key: 1d is C major, 1m A minor
    [InlineData("1d", "8B")]
    [InlineData("1m", "8A")]
    [InlineData("6m", "1A")]
    [InlineData("12m", "7A")]
    public void Parse_ReadsKeyTags(string tag, string camelot) => Assert.Equal(camelot, MusicalKeys.Parse(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("o")]
    [InlineData("13A")]
    [InlineData("H")]
    [InlineData("Am/8A")]
    [InlineData("unknown")]
    public void Parse_JunkIsNull(string? tag) => Assert.Null(MusicalKeys.Parse(tag));

    [Fact]
    public void FromPitchClass_CoversTheWheel()
    {
        var codes = Enumerable.Range(0, 12)
            .SelectMany(pc => new[] { MusicalKeys.FromPitchClass(pc, false), MusicalKeys.FromPitchClass(pc, true) })
            .ToHashSet();

        Assert.Equal(24, codes.Count);
        Assert.Equal("8A", MusicalKeys.FromPitchClass(9, true));
        Assert.Equal("8B", MusicalKeys.FromPitchClass(0, false));
    }

    [Theory]
    [InlineData("8A", "8A", 0)]
    [InlineData("8A", "9A", 1)]
    [InlineData("8A", "8B", 1)]
    [InlineData("12A", "1A", 1)]
    [InlineData("1A", "7A", 6)]
    [InlineData("1A", "7B", 7)]
    [InlineData("3A", "11B", 5)]
    public void Distance_StepsAroundTheWheel(string a, string b, int steps) =>
        Assert.Equal(steps, MusicalKeys.Distance(a, b));

    [Fact]
    public void Distance_UnknownIsNull() => Assert.Null(MusicalKeys.Distance("8A", null));

    [Theory]
    [InlineData("174", 174.0)]
    [InlineData("128.00", 128.0)]
    [InlineData("86,5", 86.5)]
    public void ParseBpm_ReadsTempos(string tag, double bpm) => Assert.Equal(bpm, MusicalKeys.ParseBpm(tag));

    [Theory]
    [InlineData("0")]
    [InlineData("fast")]
    [InlineData("1200")]
    public void ParseBpm_JunkIsNull(string tag) => Assert.Null(MusicalKeys.ParseBpm(tag));

    [Fact]
    public void Apply_ATagWinsOverAnEstimate()
    {
        var track = new Track { MusicalKey = "5A", MusicalKeySource = MusicalKeySource.Estimated };

        MusicalKeys.Apply(track, new KeyAndBpmTags("8A", 120));

        Assert.Equal("8A", track.MusicalKey);
        Assert.Equal(MusicalKeySource.Tag, track.MusicalKeySource);
        Assert.Equal(120, track.Bpm);
        Assert.Equal(BpmSource.Tag, track.BpmSource);
    }

    [Theory]
    [InlineData("8A", 174.0, 0.4f, false)]
    [InlineData(null, 174.0, 0.4f, true)]
    [InlineData("8A", null, 0.4f, true)]
    [InlineData("8A", 174.0, null, true)]
    public void ChangedTrack_IsAnalysedAgain_WhenKeyBpmOrMoodIsMissing(string? key, double? bpm, float? mood, bool expected)
    {
        var track = new Track { Title = "t", MusicalKey = key, Bpm = bpm, MoodAggressive = mood };
        Assert.Equal(expected, Coral.Services.ChannelWrappers.EmbeddingJob.NeedsReanalysis(track));
    }

    [Fact]
    public void Apply_ABpmTagWinsOverAnEstimate()
    {
        var track = new Track { Bpm = 87, BpmSource = BpmSource.Estimated };

        MusicalKeys.Apply(track, new KeyAndBpmTags(null, 174));

        Assert.Equal(174, track.Bpm);
        Assert.Equal(BpmSource.Tag, track.BpmSource);
    }

    [Fact]
    public void Apply_NoBpmTag_KeepsAnEstimate()
    {
        var track = new Track { Bpm = 128, BpmSource = BpmSource.Estimated };

        MusicalKeys.Apply(track, new KeyAndBpmTags(null, null));

        Assert.Equal(128, track.Bpm);
        Assert.Equal(BpmSource.Estimated, track.BpmSource);
    }

    [Fact]
    public void Apply_AGoneBpmTag_ClearsItsBpm()
    {
        var track = new Track { Bpm = 128, BpmSource = BpmSource.Tag };

        MusicalKeys.Apply(track, new KeyAndBpmTags(null, null));

        Assert.Null(track.Bpm);
        Assert.Null(track.BpmSource);
    }
}
