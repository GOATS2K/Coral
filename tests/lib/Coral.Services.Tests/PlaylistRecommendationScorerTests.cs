using Xunit;
using static Coral.Services.PlaylistRecommendationScorer;

namespace Coral.Services.Tests;

public class PlaylistRecommendationScorerTests
{
    private static readonly MoodFeatures Unknown = new(null, null, null, null, null, null, null);

    private static MoodFeatures Mood(float aggressive, float relaxed, float happy, float valence, float energy,
        string? key = "5A", double? bpm = 174) =>
        new(key, bpm, aggressive, relaxed, happy, valence, energy);

    private static PlaylistCandidate Candidate(MoodFeatures features, int rank = 0, Guid? album = null,
        Guid? artist = null, string? title = null)
    {
        var id = Guid.NewGuid();
        return new PlaylistCandidate(id, album ?? Guid.NewGuid(), [artist ?? Guid.NewGuid()],
            SongKey(title ?? id.ToString()), features, rank);
    }

    private static PlaylistProfile Playlist(params MoodFeatures[] tracks) => new(tracks);

    // BPM gate

    [Theory]
    [InlineData(174.0, true)]
    [InlineData(87.0, true)]    // half time
    [InlineData(348.0, true)]   // double time
    [InlineData(140.0, false)]
    [InlineData(178.0, true)]   // inside max + 2 %
    [InlineData(181.0, false)]
    [InlineData(167.0, true)]   // inside min - 2 %
    [InlineData(166.0, false)]
    [InlineData(null, true)]    // no BPM skips the gate
    public void PassesBpmGate_PlaylistRange(double? bpm, bool passes)
    {
        Assert.Equal(passes, PassesBpmGate([170, 172, 176], bpm));
    }

    [Fact]
    public void PassesBpmGate_PlaylistWithoutBpm_LetsAllThrough()
    {
        Assert.True(PassesBpmGate([], 120));
    }

    [Fact]
    public void Score_LeavesOutTracksOutsideTheBpmRange()
    {
        var playlist = Playlist(Mood(0.2f, 0.6f, 0.4f, 5, 5, bpm: 172), Mood(0.2f, 0.6f, 0.4f, 5, 5, bpm: 176));
        var inRange = Candidate(Mood(0.2f, 0.6f, 0.4f, 5, 5, bpm: 87));
        var outOfRange = Candidate(Mood(0.2f, 0.6f, 0.4f, 5, 5, bpm: 128));

        var scored = Score(playlist, FeatureSpread.Unit, [inRange, outOfRange]);

        Assert.Equal([inRange.TrackId], scored.Select(s => s.Candidate.TrackId));
    }

    // Mood fit

    [Fact]
    public void Score_NearestThreeBeatTheMean_WithTwoClusters()
    {
        // Calm (relaxed, happy, high valence) and dark (aggressive, high energy), 4 tracks each
        var calm = Mood(0.1f, 0.8f, 0.6f, 7, 3);
        var dark = Mood(0.8f, 0.1f, 0.1f, 3, 7);
        var playlist = Playlist(calm, calm, calm, calm, dark, dark, dark, dark);
        var inCalm = Candidate(Mood(0.12f, 0.78f, 0.58f, 6.8f, 3.2f));
        var atMean = Candidate(Mood(0.45f, 0.45f, 0.35f, 5, 5));

        var scored = Score(playlist, FeatureSpread.Unit, [atMean, inCalm]);

        Assert.Equal(inCalm.TrackId, scored[0].Candidate.TrackId);
        Assert.True(scored[0].Score < 0.5 * scored[1].Score);
    }

    [Fact]
    public void MoodFit_MeanOfTheThreeNearest()
    {
        double[][] playlist = [[0, 0, 0, 0, 0], [1, 0, 0, 0, 0], [2, 0, 0, 0, 0], [10, 0, 0, 0, 0]];

        Assert.Equal(1.0, MoodFit(playlist, [0, 0, 0, 0, 0]), 6);
        // Fewer than three: the mean of those there are
        Assert.Equal(0.5, MoodFit(playlist[..2], [0, 0, 0, 0, 0]), 6);
    }

    [Fact]
    public void Scale_SpreadMakesMoodAndValenceWeighAlike()
    {
        var spread = new FeatureSpread(0.12, 0.12, 0.12, 1, 1);
        var playlist = new[] { Scale(Mood(0.5f, 0.5f, 0.5f, 5, 5), spread) };

        var moodGap = MoodFit(playlist, Scale(Mood(0.62f, 0.5f, 0.5f, 5, 5), spread));
        var valenceGap = MoodFit(playlist, Scale(Mood(0.5f, 0.5f, 0.5f, 6, 5), spread));

        Assert.Equal(1.0, moodGap, 3);
        Assert.Equal(1.0, valenceGap, 3);
    }

    // Key

    [Theory]
    [InlineData("5A", true)]    // the same key
    [InlineData("6A", true)]    // 1 step
    [InlineData("5B", true)]    // relative major
    [InlineData("7A", false)]   // 2 steps
    [InlineData("11B", false)]
    [InlineData(null, false)]   // unknown
    public void KeyCompatible_WithinOneStep(string? key, bool compatible)
    {
        Assert.Equal(compatible, KeyCompatible(["5A", "5A", "5A"], key));
    }

    [Fact]
    public void KeyCompatible_NearUnderFivePercent_IsNotCompatible()
    {
        // 1 of 40 is 2.5 %; 2 of 40 is 5 %
        var playlist = Enumerable.Repeat<string?>("5A", 39).Append("11B").ToList();
        Assert.False(KeyCompatible(playlist, "11B"));

        playlist = Enumerable.Repeat<string?>("5A", 38).Append("11B").Append("11B").ToList();
        Assert.True(KeyCompatible(playlist, "11B"));
    }

    [Fact]
    public void KeyCompatible_PlaylistWithoutKeys_AllCompatible()
    {
        Assert.True(KeyCompatible([null, "not a key"], "3B"));
        Assert.True(KeyCompatible([], null));
    }

    [Fact]
    public void Score_AddsThePenaltyForAnIncompatibleOrUnknownKey()
    {
        var playlist = Playlist(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: "5A"));
        var near = Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: "6A"));
        var far = Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: "11A"));
        var none = Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: null));

        var scores = Score(playlist, FeatureSpread.Unit, [near, far, none])
            .ToDictionary(s => s.Candidate.TrackId, s => s.Score);

        Assert.Equal(0, scores[near.TrackId], 6);
        Assert.Equal(KeyMismatchPenalty, scores[far.TrackId], 6);
        Assert.Equal(KeyMismatchPenalty, scores[none.TrackId], 6);
    }

    // Spread

    [Fact]
    public void Pick_NoKeyDominates()
    {
        // 30 equal candidates in 4A and 10 in other keys, all with the same fit
        var candidates = Enumerable.Range(0, 40)
            .Select(i => new ScoredCandidate(
                Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: i < 30 ? "4A" : new[] { "3A", "5A", "4B" }[i % 3]), i),
                0.5))
            .ToList();
        var keyOf = candidates.ToDictionary(s => s.Candidate.TrackId, s => s.Candidate.Features.MusicalKey);

        var picks = Pick(candidates, 20, new Random(1));

        Assert.Equal(20, picks.Count);
        Assert.True(picks.Count(id => keyOf[id] == "4A") <= 10);
    }

    [Fact]
    public void Pick_SpreadsArtists()
    {
        var artist = Guid.NewGuid();
        var a = new ScoredCandidate(Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: "1A"), artist: artist), 0.10);
        var b = new ScoredCandidate(Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: "2A"), artist: artist), 0.11);
        var c = new ScoredCandidate(Candidate(Mood(0.3f, 0.5f, 0.4f, 5, 5, key: "3A")), 0.14);

        // b costs 0.11 + 0.05 after a; c costs 0.14
        Assert.Equal([a.Candidate.TrackId, c.Candidate.TrackId, b.Candidate.TrackId],
            Pick([a, b, c], 3, new Random(1), window: 1));
    }

    [Fact]
    public void Pick_OnePerAlbum()
    {
        var album = Guid.NewGuid();
        var a = new ScoredCandidate(Candidate(Unknown, album: album), 0.1);
        var b = new ScoredCandidate(Candidate(Unknown, album: album), 0.2);
        var c = new ScoredCandidate(Candidate(Unknown), 0.3);

        Assert.Equal([a.Candidate.TrackId, c.Candidate.TrackId], Pick([a, b, c], 10, new Random(1), window: 1));
    }

    [Fact]
    public void Pick_SameSongOnce()
    {
        var original = new ScoredCandidate(Candidate(Unknown, title: "Blank Pages (Original Mix)"), 0.1);
        var untagged = new ScoredCandidate(Candidate(Unknown, title: "Halogenix - Blank Pages"), 0.2);
        var vip = new ScoredCandidate(Candidate(Unknown, title: "Blank Pages [VIP]"), 0.3);
        var other = new ScoredCandidate(Candidate(Unknown, title: "Other"), 0.4);

        Assert.Equal([original.Candidate.TrackId, other.Candidate.TrackId],
            Pick([original, untagged, vip, other], 10, new Random(1)));
    }

    [Theory]
    [InlineData("Blank Pages (Original Mix)", "blank pages")]
    [InlineData("Title (VIP) [Remastered]", "title")]
    [InlineData("Artist - Title (Mix)", "title")]
    [InlineData("  Spaced  ", "spaced")]
    [InlineData("A - B - C", "b - c")]
    public void SongKey_AsTheScript(string title, string key)
    {
        Assert.Equal(key, SongKey(title));
    }

    // Missing features

    [Fact]
    public void Score_UnratedAfterTheBestRated_InEmbeddingOrder()
    {
        var playlist = Playlist(Mood(0.3f, 0.5f, 0.4f, 5, 5), Mood(0.3f, 0.5f, 0.4f, 5, 5));
        var rated = Enumerable.Range(0, 8)
            .Select(i => Candidate(Mood(0.3f + i * 0.05f, 0.5f, 0.4f, 5, 5), rank: i))
            .ToList();
        var unratedLate = Candidate(Unknown with { MusicalKey = "5A", Valence = 5 }, rank: 20);
        var unratedEarly = Candidate(Unknown with { MusicalKey = "5A" }, rank: 9);

        var order = Score(playlist, FeatureSpread.Unit, [.. rated, unratedLate, unratedEarly])
            .Select(s => s.Candidate.TrackId)
            .ToList();

        // The upper quartile of 8 fits is the 6th: the unrated come after it, the earlier one first
        Assert.Equal(rated.Take(6).Select(c => c.TrackId), order.Take(6));
        Assert.Equal(unratedEarly.TrackId, order[6]);
        Assert.Equal(unratedLate.TrackId, order[7]);
    }

    [Fact]
    public void Score_NothingRated_FollowsEmbeddingOrder()
    {
        var playlist = Playlist(Unknown, Unknown);
        var candidates = Enumerable.Range(0, 5).Select(i => Candidate(Unknown, rank: 4 - i)).ToList();

        var scored = Score(playlist, FeatureSpread.Unit, candidates);

        Assert.Equal(candidates.OrderBy(c => c.EmbeddingRank).Select(c => c.TrackId),
            scored.Select(s => s.Candidate.TrackId));
        Assert.Equal(candidates.OrderBy(c => c.EmbeddingRank).Select(c => c.TrackId),
            Pick(scored, 5, new Random(1), window: 1));
    }

    // The draw

    private static List<ScoredCandidate> Pool(int count = 200) =>
        Enumerable.Range(0, count)
            .Select(i => new ScoredCandidate(Candidate(Unknown, rank: i), i * 0.01))
            .ToList();

    [Fact]
    public void Pick_DifferentSeeds_DifferentLists_SameSeed_SameList()
    {
        var pool = Pool();

        var first = Pick(pool, 50, new Random(1));
        var again = Pick(pool, 50, new Random(1));
        var other = Pick(pool, 50, new Random(2));

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
    }

    [Fact]
    public void Pick_BestFirstMostOften()
    {
        var pool = Pool();
        var best = pool[0].Candidate.TrackId;

        var firsts = Enumerable.Range(0, 200).Select(seed => Pick(pool, 1, new Random(seed))[0]).ToList();

        var counts = firsts.GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(best, counts.MaxBy(pair => pair.Value).Key);
        Assert.All(firsts, id => Assert.Contains(id, pool.Take(DrawWindow).Select(s => s.Candidate.TrackId)));
    }

    // Bands

    /// <summary>Candidates in two bands, each on its own album and in a compatible key; the core ones score better.</summary>
    private static List<ScoredCandidate> TwoBands(int core, int edge) =>
        Enumerable.Range(0, core).Select(i => new ScoredCandidate(Candidate(Mood(0, 0, 0, 0, 0), i) with { Band = 0 }, 0.1))
            .Concat(Enumerable.Range(0, edge).Select(i =>
                new ScoredCandidate(Candidate(Mood(0, 0, 0, 0, 0), core + i) with { Band = 1 }, 0.4)))
            .ToList();

    [Fact]
    public void Pick_Quotas_FollowThePlaylistsMix()
    {
        var pool = TwoBands(100, 100);
        var edge = pool.Where(s => s.Candidate.Band == 1).Select(s => s.Candidate.TrackId).ToHashSet();

        var picks = Pick(pool, 50, new Random(1), quotas: [35, 15]);
        var unbanded = Pick(pool, 50, new Random(1));

        Assert.Equal(50, picks.Count);
        Assert.Equal(15, picks.Count(edge.Contains));
        // Without quotas the better-scoring core takes nearly every pick
        Assert.True(unbanded.Count(edge.Contains) < 5);
    }

    [Fact]
    public void Pick_Quotas_FewCandidatesInABand_FilledFromTheOthers()
    {
        var pool = TwoBands(100, 4);
        var edge = pool.Where(s => s.Candidate.Band == 1).Select(s => s.Candidate.TrackId).ToHashSet();

        var picks = Pick(pool, 50, new Random(1), quotas: [25, 25]);

        Assert.Equal(50, picks.Count);
        Assert.Equal(4, picks.Count(edge.Contains));
    }

    // The user's proof of concept

    private sealed record ScriptRow(int Id, string Title, string Artist, string Album, string Key, double Bpm,
        float Aggressive, float Relaxed, float Happy, float Valence, float Energy);

    /// <summary>
    /// A fake library made by /job/work/parity/parity.py (plan 317): rows 0-7 are the playlist (two clusters), the
    /// rest candidates. 40 is an untagged copy of song 9.
    /// </summary>
    private static readonly ScriptRow[] ScriptLibrary =
    [
        new(0, "Pl 0", "P0", "pa0", "4A", 172, 0.029f, 0.729f, 0.46f, 6.22f, 3.27f),
        new(1, "Pl 1", "P1", "pa1", "5A", 174, 0.106f, 0.639f, 0.525f, 5.82f, 4.34f),
        new(2, "Pl 2", "P2", "pa2", "6A", 175, 0f, 0.712f, 0.657f, 5.48f, 4.54f),
        new(3, "Pl 3", "P3", "pa3", "8B", 170, 0.188f, 0.682f, 0.425f, 5.9f, 4.32f),
        new(4, "Pl 4", "P0", "pa4", "4A", 172, 0.356f, 0.728f, 0.502f, 5.15f, 4.13f),
        new(5, "Pl 5", "P1", "pa5", "5A", 174, 0.541f, 0.219f, 0.16f, 3.86f, 7.07f),
        new(6, "Pl 6", "P2", "pa6", "6A", 175, 0.556f, 0.162f, 0.15f, 3.73f, 6.32f),
        new(7, "Pl 7", "P3", "pa7", "8B", 170, 0.743f, 0.201f, 0.117f, 3.88f, 6.23f),
        new(8, "Song 8", "X2", "a8", "2A", 176, 0.458f, 0.643f, 0.201f, 4.94f, 5.71f),
        new(9, "Song 9", "X3", "a9", "12B", 173, 0.003f, 0.631f, 0.551f, 6.52f, 4.11f),
        new(10, "Song 10", "P0", "a10", "3B", 174, 0.627f, 0.299f, 0.142f, 3.17f, 6.74f),
        new(11, "Song 11", "P1", "a11", "7B", 87, 0.648f, 0.36f, 0.239f, 4.57f, 4.54f),
        new(12, "Song 12", "X1", "a12", "6B", 140, 0.037f, 0.69f, 0.451f, 6.19f, 5.16f),
        new(13, "Song 13", "X2", "a0", "5B", 176, 0.69f, 0.224f, 0.283f, 3.74f, 5.84f),
        new(14, "Song 14 (VIP)", "X3", "a1", "5A", 173, 0.59f, 0.477f, 0.372f, 4.93f, 5.89f),
        new(15, "Song 15", "P0", "a2", "6B", 174, 0.023f, 0.695f, 0.524f, 5.02f, 4.01f),
        new(16, "Song 16", "P1", "a3", "1B", 87, 0.661f, 0.129f, 0.176f, 3.5f, 6.98f),
        new(17, "Song 17", "X1", "a4", "3B", 140, 0.672f, 0.511f, 0.439f, 3.84f, 4.18f),
        new(18, "Song 18", "X2", "a5", "10B", 176, 0.163f, 0.651f, 0.487f, 6.44f, 3.61f),
        new(19, "Song 19", "X3", "a6", "2B", 173, 0.669f, 0.068f, 0.205f, 4.68f, 6.62f),
        new(20, "Song 20", "P0", "a7", "5A", 174, 0.48f, 0.593f, 0.419f, 4.95f, 5.33f),
        new(21, "Song 21 (VIP)", "P1", "a8", "6A", 87, 0.221f, 0.67f, 0.497f, 5.58f, 4.0f),
        new(22, "Song 22", "X1", "a9", "6B", 140, 0.638f, 0.189f, 0.184f, 3.71f, 6.62f),
        new(23, "Song 23", "X2", "a10", "4A", 176, 0.513f, 0.369f, 0.417f, 4.39f, 4.68f),
        new(24, "Song 24", "X3", "a11", "3B", 173, 0.193f, 0.581f, 0.424f, 5.69f, 4.41f),
        new(25, "Song 25", "P0", "a12", "9A", 174, 0.536f, 0.179f, 0.29f, 3.26f, 5.9f),
        new(26, "Song 26", "P1", "a0", "10B", 87, 0.354f, 0.5f, 0.378f, 4.97f, 5.46f),
        new(27, "Song 27", "X1", "a1", "3A", 140, 0.174f, 0.77f, 0.436f, 5.4f, 3.0f),
        new(28, "Song 28 (VIP)", "X2", "a2", "12B", 176, 0.784f, 0.324f, 0.247f, 3.34f, 7.08f),
        new(29, "Song 29", "X3", "a3", "2A", 173, 0.525f, 0.472f, 0.317f, 4.43f, 4.42f),
        new(30, "Song 30", "P0", "a4", "8A", 174, 0.281f, 0.585f, 0.458f, 5.88f, 3.76f),
        new(31, "Song 31", "P1", "a5", "10A", 87, 0.502f, 0.224f, 0.111f, 3.69f, 6.75f),
        new(32, "Song 32", "X1", "a6", "3B", 140, 0.478f, 0.409f, 0.328f, 5.12f, 5.12f),
        new(33, "Song 33", "X2", "a7", "1A", 176, 0.208f, 0.637f, 0.637f, 5.88f, 3.18f),
        new(34, "Song 34", "X3", "a8", "9A", 173, 0.73f, 0.269f, 0.09f, 2.92f, 5.69f),
        new(35, "Song 35 (VIP)", "P0", "a9", "12A", 174, 0.475f, 0.251f, 0.282f, 4.66f, 6.08f),
        new(36, "Song 36", "P1", "a10", "10B", 87, 0.14f, 0.816f, 0.509f, 5.54f, 4.13f),
        new(37, "Song 37", "X1", "a11", "1B", 140, 0.732f, 0.217f, 0.285f, 3.47f, 6.01f),
        new(38, "Song 38", "X2", "a12", "4B", 176, 0.431f, 0.455f, 0.264f, 3.63f, 5.34f),
        new(39, "Song 39", "X3", "a0", "2B", 173, 0.03f, 0.633f, 0.455f, 6.07f, 4.51f),
        new(40, "P0 - Song 9", "Unknown Artist", "a99", "5A", 174, 0.003f, 0.631f, 0.551f, 6.52f, 4.11f),
    ];

    [Fact]
    public void Pick_WindowOne_MatchesTheScript()
    {
        var guids = ScriptLibrary.ToDictionary(r => r.Id, _ => Guid.NewGuid());
        var names = new Dictionary<string, Guid>();
        Guid NameId(string name) => names.TryGetValue(name, out var id) ? id : names[name] = Guid.NewGuid();
        MoodFeatures Features(ScriptRow r) =>
            new(r.Key, r.Bpm, r.Aggressive, r.Relaxed, r.Happy, r.Valence, r.Energy);

        static double Deviation(IEnumerable<double> values)
        {
            var list = values.ToList();
            var mean = list.Average();
            return Math.Sqrt(list.Average(v => (v - mean) * (v - mean)));
        }

        var spread = new FeatureSpread(
            Deviation(ScriptLibrary.Select(r => (double)r.Aggressive)),
            Deviation(ScriptLibrary.Select(r => (double)r.Relaxed)),
            Deviation(ScriptLibrary.Select(r => (double)r.Happy)),
            Deviation(ScriptLibrary.Select(r => (double)r.Valence)),
            Deviation(ScriptLibrary.Select(r => (double)r.Energy)));
        var playlist = ScriptLibrary.Take(8).ToList();
        var songsInPlaylist = playlist.Select(r => SongKey(r.Title)).ToHashSet();
        var candidates = ScriptLibrary.Skip(8)
            .Select(r => new PlaylistCandidate(guids[r.Id], NameId("album " + r.Album), [NameId(r.Artist)],
                SongKey(r.Title), Features(r), r.Id))
            .Where(c => !songsInPlaylist.Contains(c.SongKey));

        var scored = Score(new PlaylistProfile(playlist.Select(Features).ToList()), spread, candidates);
        var picks = Pick(scored, 25, new Random(1), window: 1);

        var byGuid = guids.ToDictionary(pair => pair.Value, pair => pair.Key);
        Assert.Equal([21, 30, 31, 40, 39, 15, 24, 16, 36, 19, 33, 25, 35, 14], picks.Select(id => byGuid[id]));
    }
}
