namespace Coral.Services;

/// <summary>
/// Recommendations for a list of playlist tracks: the embedding search finds the candidates, then
/// <see cref="PlaylistRecommendationScorer"/> scores and draws them. Reads only. Used by the playlist endpoint and by
/// the measuring tool, so the tool measures what the endpoint does.
/// </summary>
public class PlaylistRecommender(ILibraryService libraryService)
{
    /// <summary>How many playlist tracks seed the embedding search (<see cref="PlaylistRecommendationScorer.ChooseSeeds"/>).</summary>
    private const int RecommendationSeeds = 20;

    public const int RecommendationLimit = 50;

    /// <summary>A track from the seeds' pools: how many seeds listed it, and its best place in their lists.</summary>
    private sealed record PoolEntry(Guid TrackId, int Seeds, int BestRank);

    /// <summary>
    /// Up to <paramref name="limit"/> track ids, best matches most likely first. <paramref name="newestFirst"/>: the
    /// playlist's tracks, newest add first, no repeats. <paramref name="random"/> drives every draw, so the same
    /// seed on the same library gives the same list.
    /// </summary>
    public async Task<List<Guid>> Recommend(IReadOnlyList<Guid> newestFirst, Random random,
        int limit = RecommendationLimit)
    {
        var seeds = PlaylistRecommendationScorer.ChooseSeeds(newestFirst, RecommendationSeeds, random);

        // The embedding search finds the candidates: the merged pools, most seeds first, then best rank
        var poolsBySeed = await libraryService.GetRecommendationPools(seeds);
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

        var inPlaylist = newestFirst.ToHashSet();
        var tracks = await libraryService.GetMoodFeatures(inPlaylist.Concat(merged.Keys));
        var playlistTracks = inPlaylist.Where(tracks.ContainsKey).Select(id => tracks[id]).ToList();
        var songsInPlaylist = playlistTracks.Select(t => PlaylistRecommendationScorer.SongKey(t.Title)).ToHashSet();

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

        // Re-ranked by BPM, mood and key, then drawn
        var scored = PlaylistRecommendationScorer.Score(
            new PlaylistProfile(playlistTracks.Select(t => t.Features).ToList()),
            await libraryService.GetFeatureSpread(),
            candidates);
        return PlaylistRecommendationScorer.Pick(scored, limit, random);
    }
}
