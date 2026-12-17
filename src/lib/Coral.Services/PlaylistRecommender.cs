namespace Coral.Services;

/// <summary>
/// Recommendations for a list of playlist tracks: every track seeds the embedding search, candidates farther from the
/// playlist's centre than its farthest track are dropped, then <see cref="PlaylistRecommendationScorer"/> scores them
/// and draws as many from each distance band as the playlist has there (<see cref="PlaylistSpread"/>). Reads only.
/// Used by the playlist endpoint and by the measuring tool, so the tool measures what the endpoint does.
/// </summary>
public class PlaylistRecommender(ILibraryService libraryService, IEmbeddingService embeddingService)
{
    /// <summary>
    /// The most playlist tracks that seed the embedding search. A longer playlist uses this many, drawn at random.
    /// The search scores every seed in one scan, one column per seed.
    /// </summary>
    public const int MaxSeeds = 100;

    public const int RecommendationLimit = 50;

    /// <summary>
    /// The neighbours searched over all seeds together: 317's 20 seeds × 400. With more seeds each gets fewer, so a
    /// long playlist costs about the same as 317's search. Each seed's ranked list keeps at most 100 anyway.
    /// </summary>
    public const int SearchBudget = 20 * RecommendationRanker.PoolSize;

    /// <summary>The fewest neighbours a seed's search returns.</summary>
    public const int MinPoolPerSeed = 50;

    /// <summary>A track from the seeds' pools: how many seeds listed it, and its best place in their lists.</summary>
    private sealed record PoolEntry(Guid TrackId, int Seeds, int BestRank);

    /// <summary>
    /// Up to <paramref name="limit"/> track ids, best matches most likely first. <paramref name="playlistTracks"/>:
    /// the playlist's tracks, no repeats. <paramref name="random"/> drives every draw, so the same seed on the same
    /// library gives the same list.
    /// </summary>
    public async Task<List<Guid>> Recommend(IReadOnlyList<Guid> playlistTracks, Random random,
        int limit = RecommendationLimit)
    {
        // Every track is a seed, the playlist's outliers too, so the candidates cover its whole range
        var seeds = playlistTracks.Count <= MaxSeeds
            ? playlistTracks.ToList()
            : playlistTracks.OrderBy(_ => random.Next()).Take(MaxSeeds).ToList();

        // The embedding search finds the candidates: the merged pools, most seeds first, then best rank
        var poolSize = Math.Clamp(SearchBudget / Math.Max(1, seeds.Count), MinPoolPerSeed, RecommendationRanker.PoolSize);
        var poolsBySeed = await libraryService.GetRecommendationPools(seeds, poolSize);
        var merged = new Dictionary<Guid, PoolEntry>();
        foreach (var pool in seeds.Select(s => poolsBySeed.GetValueOrDefault(s, [])))
        {
            for (var rank = 0; rank < pool.Count; rank++)
            {
                var id = pool[rank];
                merged[id] = merged.TryGetValue(id, out var seen)
                    ? new PoolEntry(id, seen.Seeds + 1, Math.Min(seen.BestRank, rank))
                    : new PoolEntry(id, 1, rank);
            }
        }

        var inPlaylist = playlistTracks.ToHashSet();
        var tracks = await libraryService.GetMoodFeatures(inPlaylist.Concat(merged.Keys));
        var playlistMoods = inPlaylist.Where(tracks.ContainsKey).Select(id => tracks[id]).ToList();
        var songsInPlaylist = playlistMoods.Select(t => PlaylistRecommendationScorer.SongKey(t.Title)).ToHashSet();

        var candidates = merged.Values
            .OrderByDescending(c => c.Seeds)
            .ThenBy(c => c.BestRank)
            .Where(c => !inPlaylist.Contains(c.TrackId) && tracks.ContainsKey(c.TrackId))
            .Select(c => tracks[c.TrackId])
            .Select((t, rank) => new PlaylistCandidate(t.Id, t.AlbumId, t.MainArtistIds,
                PlaylistRecommendationScorer.SongKey(t.Title), t.Features, rank))
            .Where(c => !songsInPlaylist.Contains(c.SongKey))
            .ToList();
        if (candidates.Count == 0)
        {
            return [];
        }

        // The playlist's spread: each candidate's band, and none farther out than the playlist's farthest track
        var embeddings = await embeddingService.GetEmbeddingsAsync(playlistTracks.ToList());
        var spread = PlaylistSpread.From(playlistTracks.Where(embeddings.ContainsKey).Select(id => embeddings[id]).ToList());
        List<int>? quotas = null;
        if (spread != null)
        {
            var distances = await embeddingService.GetDistancesAsync(spread.Centre,
                candidates.Select(c => c.TrackId).ToList());
            candidates = candidates
                .Where(c => distances.ContainsKey(c.TrackId))
                .Select(c => c with { Band = spread.Bands.BandOf(distances[c.TrackId]) })
                .Where(c => c.Band >= 0)
                .ToList();
            quotas = PlaylistSpread.Quotas(spread.Bands, spread.PlaylistDistances, limit);
        }

        // Re-ranked by BPM, mood and key, then drawn band by band
        var scored = PlaylistRecommendationScorer.Score(
            new PlaylistProfile(playlistMoods.Select(t => t.Features).ToList()),
            await libraryService.GetFeatureSpread(),
            candidates);
        return PlaylistRecommendationScorer.Pick(scored, limit, random, quotas: quotas);
    }
}
