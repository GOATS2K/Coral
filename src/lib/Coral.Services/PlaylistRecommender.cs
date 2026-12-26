namespace Coral.Services;

/// <summary>
/// Recommendations for a list of playlist tracks: up to <see cref="MaxSeeds"/> tracks from across the playlist's range
/// seed the embedding search, candidates farther from the playlist's centre than its farthest track are dropped, then
/// <see cref="PlaylistRecommendationScorer"/> scores them and draws as many from each distance band as the playlist has
/// there (<see cref="PlaylistSpread"/>). Reads only. Used by the playlist endpoint and by the measuring tool, so the
/// tool measures what the endpoint does.
/// </summary>
public class PlaylistRecommender(ILibraryService libraryService, IEmbeddingService embeddingService)
{
    /// <summary>
    /// The most playlist tracks that seed the embedding search, as in 317. The search's time grows with the seeds:
    /// every seed of a 60-track playlist took three times as long on a 28,000-track library, and one scan with all of
    /// them overran DuckDB's 1 GB cap.
    /// </summary>
    public const int MaxSeeds = 20;

    /// <summary>
    /// The first picks are drawn band by band, as the playlist's tracks are spread. With a higher limit the rest of
    /// what fits the playlist follows, from every band, so the first ones are the same.
    /// </summary>
    public const int DefaultLimit = 50;

    /// <summary>A track from the seeds' pools: how many seeds listed it, and its best place in their lists.</summary>
    private sealed record PoolEntry(Guid TrackId, int Seeds, int BestRank);

    /// <summary>
    /// Up to <paramref name="limit"/> track ids, best matches most likely first. <paramref name="playlistTracks"/>:
    /// the playlist's tracks, no repeats. <paramref name="random"/> drives every draw, so the same seed on the same
    /// library gives the same list.
    /// </summary>
    public async Task<List<Guid>> Recommend(IReadOnlyList<Guid> playlistTracks, Random random,
        int limit = DefaultLimit)
    {
        // The playlist's spread: its centre, its tracks' distances and the bands they make
        var embeddings = await embeddingService.GetEmbeddingsAsync(playlistTracks.ToList());
        var embedded = playlistTracks.Where(embeddings.ContainsKey).ToList();
        var spread = PlaylistSpread.From(embedded.Select(id => embeddings[id]).ToList());

        // Seeds from every band, the edge too, so the candidates cover the playlist's whole range. Without a spread,
        // any of the playlist's tracks (the search skips those without an embedding)
        var seeds = PlaylistSpread.ChooseSeeds(spread == null ? playlistTracks : embedded, spread, MaxSeeds, random);

        // The embedding search finds the candidates: the merged pools, most seeds first, then best rank
        // With a spread, the same scan gives each pool track's distance to the playlist's centre
        var pools = spread == null
            ? new PlaylistPools(await libraryService.GetRecommendationPools(seeds), [])
            : await libraryService.GetPlaylistPools(seeds.ToDictionary(id => id, id => embeddings[id]), spread.Centre);
        var poolsBySeed = pools.BySeed;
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

        // Each candidate's band, and none farther out than the playlist's farthest track
        List<int>? quotas = null;
        if (spread != null)
        {
            var distances = pools.FromCentre;
            candidates = candidates
                .Where(c => distances.ContainsKey(c.TrackId))
                .Select(c => c with { Band = spread.Bands.BandOf(distances[c.TrackId]) })
                .Where(c => c.Band >= 0)
                .ToList();
            quotas = PlaylistSpread.Quotas(spread.Bands, spread.PlaylistDistances, Math.Min(limit, DefaultLimit));
        }

        // Re-ranked by BPM, mood, key and the user's skips and likes, then drawn band by band
        var scored = PlaylistRecommendationScorer.Score(
            new PlaylistProfile(playlistMoods.Select(t => t.Features).ToList()),
            await libraryService.GetFeatureSpread(),
            candidates,
            await libraryService.GetListeningSignal(candidates.Select(c => c.TrackId).ToList()));
        return PlaylistRecommendationScorer.Pick(scored, limit, random, quotas: quotas);
    }
}
