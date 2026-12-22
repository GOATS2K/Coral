using Coral.Services.Helpers;

namespace Coral.Services;

/// <summary>What the ranking knows about a track besides its embedding. Any value may be null (unknown).</summary>
public sealed record TrackFeatures(string? MusicalKey, double? Bpm, float? MoodAggressive, float? MoodRelaxed, float? MoodHappy);

/// <summary>A track the embedding search found near the seed.</summary>
/// <param name="MainArtistIds">The track's main artists.</param>
public sealed record RankCandidate(Guid TrackId, double Distance, Guid AlbumId, IReadOnlyCollection<Guid> MainArtistIds,
    TrackFeatures Features);

/// <summary>
/// Orders a track's recommendations. Tracks within <see cref="CloseDistance"/> of the seed are always candidates.
/// Tracks up to <see cref="MaxDistance"/> are candidates only when they pass <see cref="PassesGate"/>: close to the
/// seed in BPM, mood and key. Then the list is built one pick at a time: the next pick is the candidate with the
/// lowest distance plus a penalty for each earlier pick by the same artist, from the same album, or in the same key.
/// The embedding keeps neighbours close in key (a semitone shift moves a track more than its nearest neighbour is
/// away), so without the key penalty lists stay within one or two steps of the seed's key. The user's listening
/// signal (<see cref="ListeningSignal.TrackCost"/>) is added to each candidate's cost.
/// </summary>
public static class RecommendationRanker
{
    /// <summary>
    /// How many neighbours the embedding search returns for the ranking to choose from. A pool larger than the list
    /// lets the ranking reach other keys: in a large library the 100 nearest tracks are nearly all within
    /// <see cref="CloseDistance"/>, so ranking only those would reorder the same tracks.
    /// </summary>
    public const int PoolSize = 400;

    /// <summary>The most recommendations a track gets. Radio plays from these.</summary>
    public const int MaxResults = 100;

    /// <summary>Candidates this close are kept as they are.</summary>
    public const double CloseDistance = 0.2;

    /// <summary>Candidates up to this distance are kept when they pass the gate.</summary>
    public const double MaxDistance = 0.3;

    public const double SameArtistPenalty = 0.03;
    public const double SameAlbumPenalty = 0.03;
    public const double SameKeyPenalty = 0.04;

    /// <summary>The gate: BPM within 6 % (or half or double), each mood score within 0.15, key within 2 steps.</summary>
    public const double MaxBpmRatio = 0.06;
    public const double MaxMoodGap = 0.15;
    public const int MaxKeySteps = 2;

    /// <summary>
    /// The candidates to recommend, in order, at most <paramref name="limit"/>. <paramref name="signal"/>: the user's
    /// listening signal by track; a skip raises a candidate's cost, closeness to a liked track lowers it.
    /// </summary>
    public static List<Guid> Rank(TrackFeatures seed, IEnumerable<RankCandidate> candidates, int limit = int.MaxValue,
        IReadOnlyDictionary<Guid, TrackSignal>? signal = null)
    {
        var pending = candidates
            .Where(c => c.Distance <= CloseDistance || (c.Distance <= MaxDistance && PassesGate(seed, c.Features)))
            .ToList();

        var picked = new List<Guid>(pending.Count);
        var artistCounts = new Dictionary<Guid, int>();
        var albumCounts = new Dictionary<Guid, int>();
        var keyCounts = new Dictionary<string, int>();
        while (pending.Count > 0 && picked.Count < limit)
        {
            var best = 0;
            var bestCost = double.MaxValue;
            for (var i = 0; i < pending.Count; i++)
            {
                var c = pending[i];
                var cost = c.Distance
                           + ListeningSignal.TrackCost(signal?.GetValueOrDefault(c.TrackId))
                           + SameArtistPenalty * c.MainArtistIds.Sum(a => artistCounts.GetValueOrDefault(a))
                           + SameAlbumPenalty * albumCounts.GetValueOrDefault(c.AlbumId)
                           + SameKeyPenalty * (c.Features.MusicalKey is { } key ? keyCounts.GetValueOrDefault(key) : 0);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = i;
                }
            }

            var pick = pending[best];
            pending.RemoveAt(best);
            picked.Add(pick.TrackId);
            foreach (var artist in pick.MainArtistIds)
                artistCounts[artist] = artistCounts.GetValueOrDefault(artist) + 1;
            albumCounts[pick.AlbumId] = albumCounts.GetValueOrDefault(pick.AlbumId) + 1;
            if (pick.Features.MusicalKey is { } pickKey)
                keyCounts[pickKey] = keyCounts.GetValueOrDefault(pickKey) + 1;
        }

        return picked;
    }

    /// <summary>
    /// Whether a farther candidate is close enough to the seed in BPM, mood and key. A check is skipped when either
    /// track lacks its value; a candidate with no check left fails, so tracks without tags or mood keep the
    /// closer limit.
    /// </summary>
    public static bool PassesGate(TrackFeatures seed, TrackFeatures candidate)
    {
        var checks = 0;

        if (seed.Bpm is > 0 && candidate.Bpm is > 0)
        {
            checks++;
            if (!BpmClose(seed.Bpm.Value, candidate.Bpm.Value)) return false;
        }

        if (MusicalKeys.Distance(seed.MusicalKey, candidate.MusicalKey) is { } steps)
        {
            checks++;
            if (steps > MaxKeySteps) return false;
        }

        if (seed.MoodAggressive != null && candidate.MoodAggressive != null)
        {
            checks++;
            if (Math.Abs(seed.MoodAggressive.Value - candidate.MoodAggressive.Value) > MaxMoodGap
                || Math.Abs((seed.MoodRelaxed ?? 0) - (candidate.MoodRelaxed ?? 0)) > MaxMoodGap
                || Math.Abs((seed.MoodHappy ?? 0) - (candidate.MoodHappy ?? 0)) > MaxMoodGap)
                return false;
        }

        return checks > 0;
    }

    /// <summary>Within <see cref="MaxBpmRatio"/>, counting half and double time as the same tempo (87 and 174).</summary>
    private static bool BpmClose(double a, double b) =>
        new[] { b, b * 2, b / 2 }.Any(t => Math.Abs(a - t) <= MaxBpmRatio * a);
}
