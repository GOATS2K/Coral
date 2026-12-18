using System.Text.RegularExpressions;
using Coral.Services.Helpers;

namespace Coral.Services;

/// <summary>What the playlist scoring knows about a track. Any value may be null (unknown).</summary>
/// <param name="MusicalKey">Camelot code ("8A").</param>
/// <param name="MoodAggressive">From 0 to 1, as <paramref name="MoodRelaxed"/> and <paramref name="MoodHappy"/>.</param>
/// <param name="Valence">From about 1 to 9, as <paramref name="Energy"/>.</param>
public sealed record MoodFeatures(string? MusicalKey, double? Bpm, float? MoodAggressive, float? MoodRelaxed,
    float? MoodHappy, float? Valence, float? Energy)
{
    /// <summary>Has all five mood values, so it has a place in mood space.</summary>
    public bool IsRated => MoodAggressive != null && MoodRelaxed != null && MoodHappy != null && Valence != null
                           && Energy != null;
}

/// <summary>A track as the playlist scoring loads it.</summary>
public sealed record MoodFeatureTrack(Guid Id, Guid AlbumId, string Title, IReadOnlyList<Guid> MainArtistIds,
    MoodFeatures Features);

/// <summary>
/// The library's population standard deviation of each mood value, over tracks with all five. A value of 0 or less
/// (an empty or one-track library) counts as 1.
/// </summary>
public sealed record FeatureSpread(double MoodAggressive, double MoodRelaxed, double MoodHappy, double Valence,
    double Energy)
{
    public static readonly FeatureSpread Unit = new(1, 1, 1, 1, 1);
}

/// <summary>A track from the seeds' embedding pools.</summary>
/// <param name="SongKey">From <see cref="PlaylistRecommendationScorer.SongKey"/>.</param>
/// <param name="EmbeddingRank">Its place in the embedding order: most seeds first, then best rank. 0 is first.</param>
public sealed record PlaylistCandidate(Guid TrackId, Guid AlbumId, IReadOnlyCollection<Guid> MainArtistIds,
    string SongKey, MoodFeatures Features, int EmbeddingRank);

/// <summary>The playlist's tracks.</summary>
public sealed record PlaylistProfile(IReadOnlyList<MoodFeatures> Tracks);

/// <summary>A candidate that passed the BPM gate, and its score. Lower is better.</summary>
public sealed record ScoredCandidate(PlaylistCandidate Candidate, double Score);

/// <summary>
/// Scores a playlist's candidates by how well they fit the playlist, then draws the list. The method is the user's
/// proof of concept (plan 317): a BPM gate, the mood distance to the nearest playlist tracks, key as a check, and a
/// spread over key and artist. The draw picks at random among the best few left, so each call gives a new list
/// while the best matches stay likely.
/// </summary>
public static partial class PlaylistRecommendationScorer
{
    /// <summary>The playlist's BPM range is widened by this share at each end (min × 0.98 to max × 1.02).</summary>
    public const double BpmRangeMargin = 0.02;

    /// <summary>
    /// The mood fit is the mean distance to this many nearest playlist tracks. Playlists often hold a few moods; a
    /// distance to the playlist's mean would favour tracks between them that fit none.
    /// </summary>
    public const int NearestTracks = 3;

    /// <summary>A playlist key this many Camelot steps away or closer counts as near (1: the next key or relative).</summary>
    public const int KeyMaxSteps = 1;

    /// <summary>
    /// A candidate's key is compatible when it is near at least this share of the playlist's keyed tracks. A check,
    /// never a score: scoring by how many playlist tracks are near put 20 of 25 picks in the playlist's main key.
    /// </summary>
    public const double KeyMinShare = 0.05;

    /// <summary>Added to the score of a candidate whose key is not compatible, or unknown.</summary>
    public const double KeyMismatchPenalty = 0.3;

    /// <summary>Added for each earlier pick in the same key.</summary>
    public const double SameKeyPenalty = 0.06;

    /// <summary>Added for each earlier pick by the same main artist (for each artist the two share).</summary>
    public const double SameArtistPenalty = 0.05;

    /// <summary>Each pick is drawn from this many of the lowest costs left. 1 always takes the lowest.</summary>
    public const int DrawWindow = 10;

    /// <summary>
    /// How fast the draw's weight falls with cost: exp(-(cost - lowest) / this). With 0.1 a candidate 0.1 worse is
    /// about a third as likely as the best, and one with <see cref="KeyMismatchPenalty"/> about 1/20.
    /// </summary>
    public const double DrawTemperature = 0.1;

    /// <summary>Between two candidates without mood values, next to each other in embedding order.</summary>
    public const double UnratedStep = 0.002;

    /// <summary>Seeds that are always among the seeds: the newest adds.</summary>
    public const int NewestSeeds = 5;

    /// <summary>
    /// The seed draw's weight is 1 / (1 + i / this), where i is the track's place in newest-first order. So a track
    /// added 10 tracks ago is half as likely as the newest, and 90 tracks ago a tenth.
    /// </summary>
    public const double SeedRecencyScale = 10;

    /// <summary>
    /// The candidates that pass the BPM gate, each with its score: the mood fit plus <see cref="KeyMismatchPenalty"/>
    /// when the key is not compatible. A candidate without all five mood values gets the upper quartile of the rated
    /// candidates' fits plus <see cref="UnratedStep"/> for each unrated candidate before it in embedding order. So
    /// unrated tracks mix in below the best matches, and with nothing rated the score is the embedding order.
    /// Ordered by score, then embedding order.
    /// </summary>
    public static List<ScoredCandidate> Score(PlaylistProfile playlist, FeatureSpread spread,
        IEnumerable<PlaylistCandidate> candidates)
    {
        var ratedPlaylist = playlist.Tracks.Where(t => t.IsRated).Select(t => Scale(t, spread)).ToList();
        var bpms = playlist.Tracks.Where(t => t.Bpm is > 0).Select(t => t.Bpm!.Value).ToList();
        var keys = playlist.Tracks.Select(t => t.MusicalKey).Where(IsKey).ToList();

        var passed = candidates.Where(c => PassesBpmGate(bpms, c.Features.Bpm)).ToList();
        var fits = new Dictionary<Guid, double>();
        if (ratedPlaylist.Count > 0)
        {
            foreach (var candidate in passed.Where(c => c.Features.IsRated))
                fits[candidate.TrackId] = MoodFit(ratedPlaylist, Scale(candidate.Features, spread));
        }

        var unratedBase = UpperQuartile(fits.Values.ToList());
        var unratedOrder = passed
            .Where(c => !fits.ContainsKey(c.TrackId))
            .OrderBy(c => c.EmbeddingRank)
            .Select((c, i) => new { c.TrackId, Index = i })
            .ToDictionary(x => x.TrackId, x => x.Index);

        return passed
            .Select(c =>
            {
                var fit = fits.TryGetValue(c.TrackId, out var f) ? f : unratedBase + UnratedStep * unratedOrder[c.TrackId];
                var penalty = KeyCompatible(keys, c.Features.MusicalKey) ? 0 : KeyMismatchPenalty;
                return new ScoredCandidate(c, fit + penalty);
            })
            .OrderBy(s => s.Score)
            .ThenBy(s => s.Candidate.EmbeddingRank)
            .ToList();
    }

    /// <summary>
    /// Up to <paramref name="limit"/> track ids, one pick at a time. A pick's cost is its score plus
    /// <see cref="SameKeyPenalty"/> for each earlier pick in its key and <see cref="SameArtistPenalty"/> for each
    /// earlier pick by one of its main artists. Candidates from an album or of a song already picked are left out.
    /// Each pick is drawn from the <paramref name="window"/> lowest costs, weighted by
    /// exp(-(cost - lowest) / <see cref="DrawTemperature"/>).
    /// </summary>
    public static List<Guid> Pick(IReadOnlyList<ScoredCandidate> scored, int limit, Random random,
        int window = DrawWindow)
    {
        var pending = scored.ToList();
        var picked = new List<Guid>();
        var albums = new HashSet<Guid>();
        var songs = new HashSet<string>();
        var artistCounts = new Dictionary<Guid, int>();
        var keyCounts = new Dictionary<string, int>();

        while (picked.Count < limit)
        {
            pending.RemoveAll(s => albums.Contains(s.Candidate.AlbumId) || songs.Contains(s.Candidate.SongKey));
            if (pending.Count == 0) break;

            // Ties keep the scored order (score, then embedding order)
            var best = pending
                .Select((s, i) => new DrawOption(i, Cost(s.Candidate, s.Score, artistCounts, keyCounts)))
                .OrderBy(o => o.Cost)
                .ThenBy(o => o.Index)
                .Take(Math.Max(1, window))
                .ToList();
            var choice = Draw(best, random);

            var pick = pending[choice.Index].Candidate;
            pending.RemoveAt(choice.Index);
            picked.Add(pick.TrackId);
            albums.Add(pick.AlbumId);
            songs.Add(pick.SongKey);
            foreach (var artist in pick.MainArtistIds.Distinct())
                artistCounts[artist] = artistCounts.GetValueOrDefault(artist) + 1;
            if (IsKey(pick.Features.MusicalKey))
                keyCounts[pick.Features.MusicalKey!] = keyCounts.GetValueOrDefault(pick.Features.MusicalKey!) + 1;
        }

        return picked;
    }

    /// <summary>
    /// Up to <paramref name="count"/> seeds from a playlist's tracks, newest first. The <see cref="NewestSeeds"/>
    /// newest are always in. The rest are drawn without repeats, weighted toward recent adds
    /// (<see cref="SeedRecencyScale"/>). Returned in newest-first order.
    /// </summary>
    public static List<Guid> ChooseSeeds(IReadOnlyList<Guid> newestFirst, int count, Random random)
    {
        if (newestFirst.Count <= count) return newestFirst.ToList();

        var chosen = new HashSet<int>(Enumerable.Range(0, Math.Min(NewestSeeds, count)));
        var rest = Enumerable.Range(chosen.Count, newestFirst.Count - chosen.Count).ToList();
        while (chosen.Count < count)
        {
            var total = rest.Sum(SeedWeight);
            var roll = random.NextDouble() * total;
            var at = rest.Count - 1;
            for (var i = 0; i < rest.Count; i++)
            {
                roll -= SeedWeight(rest[i]);
                if (roll >= 0) continue;
                at = i;
                break;
            }

            chosen.Add(rest[at]);
            rest.RemoveAt(at);
        }

        return chosen.Order().Select(i => newestFirst[i]).ToList();
    }

    /// <summary>
    /// The BPM gate: the candidate's BPM, half or double is within the playlist's range (<see cref="BpmRangeMargin"/>
    /// wider at each end). A candidate with no BPM, or a playlist with none, passes.
    /// </summary>
    public static bool PassesBpmGate(IReadOnlyCollection<double> playlistBpms, double? bpm)
    {
        if (bpm is not > 0 || playlistBpms.Count == 0) return true;
        var low = playlistBpms.Min() * (1 - BpmRangeMargin);
        var high = playlistBpms.Max() * (1 + BpmRangeMargin);
        return new[] { bpm.Value, bpm.Value * 2, bpm.Value / 2 }.Any(t => t >= low && t <= high);
    }

    /// <summary>The mean Euclidean distance to the <see cref="NearestTracks"/> nearest playlist points (fewer when the playlist has fewer).</summary>
    public static double MoodFit(IReadOnlyList<double[]> playlist, double[] candidate) =>
        playlist
            .Select(p => Math.Sqrt(p.Zip(candidate, (a, b) => (a - b) * (a - b)).Sum()))
            .Order()
            .Take(NearestTracks)
            .Average();

    /// <summary>
    /// Whether a key is within <see cref="KeyMaxSteps"/> of at least <see cref="KeyMinShare"/> of the playlist's keyed
    /// tracks. An unknown key is not compatible. With no keyed playlist tracks every candidate is.
    /// </summary>
    public static bool KeyCompatible(IReadOnlyCollection<string?> playlistKeys, string? key)
    {
        var keyed = playlistKeys.Where(IsKey).ToList();
        if (keyed.Count == 0) return true;
        if (!IsKey(key)) return false;
        var near = keyed.Count(k => MusicalKeys.Distance(k, key) <= KeyMaxSteps);
        return near > 0 && (double)near / keyed.Count >= KeyMinShare;
    }

    /// <summary>
    /// The same song across releases: the title in lower case, cut at its first bracket, and for an untagged
    /// "Artist - Title" file the part after " - ". "Blank Pages (Original Mix)" and "Halogenix - Blank Pages" are both
    /// "blank pages". Two songs with the same title count as one.
    /// </summary>
    public static string SongKey(string title)
    {
        var text = BracketPart().Replace(title, "").ToLowerInvariant().Trim();
        var dash = text.IndexOf(" - ", StringComparison.Ordinal);
        return dash >= 0 ? text[(dash + 3)..] : text;
    }

    /// <summary>The five mood values, each divided by its spread, so 0-1 moods and 1-9 valence and energy weigh alike.</summary>
    public static double[] Scale(MoodFeatures features, FeatureSpread spread) =>
    [
        features.MoodAggressive!.Value / Positive(spread.MoodAggressive),
        features.MoodRelaxed!.Value / Positive(spread.MoodRelaxed),
        features.MoodHappy!.Value / Positive(spread.MoodHappy),
        features.Valence!.Value / Positive(spread.Valence),
        features.Energy!.Value / Positive(spread.Energy),
    ];

    [GeneratedRegex(@"\s*[\(\[].*", RegexOptions.Singleline)]
    private static partial Regex BracketPart();

    private sealed record DrawOption(int Index, double Cost);

    private static DrawOption Draw(List<DrawOption> options, Random random)
    {
        if (options.Count == 1) return options[0];
        var lowest = options[0].Cost;
        var weights = options.Select(o => Math.Exp(-(o.Cost - lowest) / DrawTemperature)).ToList();
        var roll = random.NextDouble() * weights.Sum();
        for (var i = 0; i < options.Count; i++)
        {
            roll -= weights[i];
            if (roll < 0) return options[i];
        }

        return options[^1];
    }

    private static double Cost(PlaylistCandidate candidate, double score, Dictionary<Guid, int> artistCounts,
        Dictionary<string, int> keyCounts) =>
        score
        + SameKeyPenalty * (IsKey(candidate.Features.MusicalKey) ? keyCounts.GetValueOrDefault(candidate.Features.MusicalKey!) : 0)
        + SameArtistPenalty * candidate.MainArtistIds.Distinct().Sum(a => artistCounts.GetValueOrDefault(a));

    private static double SeedWeight(int index) => 1 / (1 + index / SeedRecencyScale);

    private static bool IsKey(string? key) => MusicalKeys.Distance(key, key) != null;

    private static double Positive(double value) => value > 0 && double.IsFinite(value) ? value : 1;

    /// <summary>The 75th percentile (nearest rank), or 0 for none.</summary>
    private static double UpperQuartile(List<double> values)
    {
        if (values.Count == 0) return 0;
        values.Sort();
        return values[(int)Math.Ceiling(0.75 * values.Count) - 1];
    }
}
