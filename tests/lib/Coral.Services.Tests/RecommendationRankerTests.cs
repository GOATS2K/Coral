using Xunit;
using static Coral.Services.RecommendationRanker;

namespace Coral.Services.Tests;

public class RecommendationRankerTests
{
    private static readonly TrackFeatures Unknown = new(null, null, null, null, null);
    private static readonly TrackFeatures Seed = new("8A", 174, 0.5f, 0.3f, 0.2f);

    private static RankCandidate Candidate(double distance, Guid? album = null, Guid? artist = null,
        TrackFeatures? features = null) =>
        new(Guid.NewGuid(), distance, album ?? Guid.NewGuid(), [artist ?? Guid.NewGuid()], features ?? Unknown);

    [Fact]
    public void Rank_NoConflict_KeepsDistanceOrder()
    {
        var candidates = new[] { Candidate(0.05), Candidate(0.10), Candidate(0.15) };

        Assert.Equal(candidates.Select(c => c.TrackId), Rank(Seed, candidates.Reverse()));
    }

    [Fact]
    public void Rank_SpreadsArtists()
    {
        var artist = Guid.NewGuid();
        var a = Candidate(0.10, artist: artist);
        var b = Candidate(0.11, artist: artist);
        var c = Candidate(0.13);

        // b costs 0.11 + 0.03 after a; c costs 0.13
        Assert.Equal([a.TrackId, c.TrackId, b.TrackId], Rank(Seed, [a, b, c]));
    }

    [Fact]
    public void Rank_SpreadsAlbums()
    {
        var album = Guid.NewGuid();
        var a = Candidate(0.10, album: album);
        var b = Candidate(0.11, album: album);
        var c = Candidate(0.13);

        Assert.Equal([a.TrackId, c.TrackId, b.TrackId], Rank(Seed, [a, b, c]));
    }

    [Fact]
    public void Rank_SpreadsKeys()
    {
        var a = Candidate(0.10, features: Unknown with { MusicalKey = "8A" });
        var b = Candidate(0.11, features: Unknown with { MusicalKey = "8A" });
        var c = Candidate(0.14, features: Unknown with { MusicalKey = "3B" });

        // b costs 0.11 + 0.04 after a; c costs 0.14
        Assert.Equal([a.TrackId, c.TrackId, b.TrackId], Rank(Seed, [a, b, c]));
    }

    [Fact]
    public void Rank_UnknownKeysAreNotPenalised()
    {
        var a = Candidate(0.10);
        var b = Candidate(0.11);
        var c = Candidate(0.14, features: Unknown with { MusicalKey = "3B" });

        Assert.Equal([a.TrackId, b.TrackId, c.TrackId], Rank(Seed, [a, b, c]));
    }

    [Fact]
    public void Rank_FartherTracksNeedTheGate()
    {
        var close = Candidate(CloseDistance);
        var passes = Candidate(0.25, features: Seed with { MusicalKey = "9A", Bpm = 172 });
        var fails = Candidate(0.25, features: Seed with { Bpm = 140 });
        var nothingKnown = Candidate(0.25);
        var tooFar = Candidate(MaxDistance + 0.01, features: Seed);

        var ranked = Rank(Seed, [close, passes, fails, nothingKnown, tooFar]);

        Assert.Equal([close.TrackId, passes.TrackId], ranked);
    }

    [Theory]
    [InlineData(174, true)]
    [InlineData(165, true)]     // within 6 %
    [InlineData(160, false)]
    [InlineData(87, true)]      // half time
    [InlineData(86.5, true)]
    [InlineData(120, false)]
    public void PassesGate_Bpm(double bpm, bool passes) =>
        Assert.Equal(passes, PassesGate(Seed, Seed with { Bpm = bpm }));

    [Theory]
    [InlineData("8A", true)]
    [InlineData("10A", true)]
    [InlineData("7B", true)]    // 1 step + the other mode
    [InlineData("11A", false)]
    [InlineData("10B", false)]  // 2 steps + the other mode
    public void PassesGate_Key(string key, bool passes) =>
        Assert.Equal(passes, PassesGate(Seed, Seed with { MusicalKey = key }));

    [Theory]
    [InlineData(0.6f, 0.3f, 0.2f, true)]
    [InlineData(0.7f, 0.3f, 0.2f, false)]
    [InlineData(0.5f, 0.5f, 0.2f, false)]
    [InlineData(0.5f, 0.3f, 0.0f, false)]
    public void PassesGate_Mood(float aggressive, float relaxed, float happy, bool passes) =>
        Assert.Equal(passes, PassesGate(Seed,
            Seed with { MoodAggressive = aggressive, MoodRelaxed = relaxed, MoodHappy = happy }));

    [Fact]
    public void PassesGate_SkipsWhatEitherTrackLacks()
    {
        // Only the key is known on both: it decides
        Assert.True(PassesGate(Seed with { Bpm = null }, Unknown with { MusicalKey = "9A", Bpm = 90 }));
        Assert.False(PassesGate(Seed with { Bpm = null }, Unknown with { MusicalKey = "2A", Bpm = 174 }));
    }

    [Fact]
    public void PassesGate_NothingToCheck_Fails() => Assert.False(PassesGate(Seed, Unknown));
}
