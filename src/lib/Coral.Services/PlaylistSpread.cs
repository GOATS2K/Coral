namespace Coral.Services;

/// <summary>
/// Distance bands around a playlist's centre. Band i holds distances up to <see cref="UpperEdges"/>[i]; the last edge
/// is the playlist's farthest track, the limit for recommendations.
/// </summary>
public sealed record SpreadBands(IReadOnlyList<double> UpperEdges)
{
    public double Limit => UpperEdges[^1];

    public int Count => UpperEdges.Count;

    /// <summary>The band a distance falls in, or -1 when it is past the limit.</summary>
    public int BandOf(double distance)
    {
        for (var i = 0; i < UpperEdges.Count; i++)
            if (distance <= UpperEdges[i]) return i;
        return -1;
    }
}

/// <summary>Each seed's ranked recommendations, and the distance of each listed track to the playlist's centre.</summary>
public sealed record PlaylistPools(Dictionary<Guid, List<Guid>> BySeed, Dictionary<Guid, double> FromCentre);

/// <summary>A playlist's centre in embedding space, its tracks' distances to it, and the bands they make.</summary>
/// <param name="PlaylistDistances">Each track's distance to the centre of the other tracks (leave-one-out).</param>
public sealed record PlaylistSpreadResult(float[] Centre, IReadOnlyList<double> PlaylistDistances, SpreadBands Bands);

/// <summary>
/// How far a playlist's tracks sit from its centre, so recommendations can follow the same mix: mostly core, a share
/// from the edges, nothing past the farthest track. Distances are cosine distances, as the embedding search uses.
/// </summary>
public static class PlaylistSpread
{
    /// <summary>The playlist's distances are cut into this many equal-count bands (quartiles).</summary>
    public const int MaxBands = 4;

    /// <summary>A band needs at least this many playlist tracks, so a short playlist has fewer bands.</summary>
    public const int MinTracksPerBand = 2;

    /// <summary>
    /// The playlist's centre, distances and bands, or null with fewer than 2 embeddings (there is no spread to keep).
    /// </summary>
    public static PlaylistSpreadResult? From(IReadOnlyList<float[]> embeddings)
    {
        if (embeddings.Count < 2) return null;
        var distances = LeaveOneOutDistances(embeddings);
        return new PlaylistSpreadResult(Centre(embeddings), distances, Bands(distances));
    }

    /// <summary>
    /// Up to <paramref name="count"/> seeds from <paramref name="tracks"/> (the playlist's tracks with embeddings, in the
    /// order of <see cref="PlaylistSpreadResult.PlaylistDistances"/>): the same number from each band, drawn at random
    /// within the band, one band at a time from the edge in. A band with too few tracks leaves its turns to the others.
    /// All tracks when there are no more than <paramref name="count"/>; a random draw when there is no spread.
    /// </summary>
    public static List<Guid> ChooseSeeds(IReadOnlyList<Guid> tracks, PlaylistSpreadResult? spread, int count,
        Random random)
    {
        if (tracks.Count <= count) return tracks.ToList();
        if (spread == null) return tracks.OrderBy(_ => random.Next()).Take(count).ToList();

        var bands = Enumerable.Range(0, spread.Bands.Count)
            .Select(band => new Queue<Guid>(tracks
                .Where((_, i) => spread.Bands.BandOf(spread.PlaylistDistances[i]) == band)
                .OrderBy(_ => random.Next())))
            .Reverse()
            .ToList();
        var seeds = new List<Guid>(count);
        while (seeds.Count < count)
        {
            foreach (var band in bands.Where(b => b.Count > 0))
            {
                if (seeds.Count == count) break;
                seeds.Add(band.Dequeue());
            }
        }

        return seeds;
    }

    /// <summary>The mean of the vectors, each scaled to length 1.</summary>
    public static float[] Centre(IReadOnlyList<float[]> vectors) =>
        Sum(vectors).Select(v => (float)(v / vectors.Count)).ToArray();

    /// <summary>1 minus the cosine of the angle between the two vectors. 1 when either is all zeros.</summary>
    public static double CosineDistance(IReadOnlyList<float> a, IReadOnlyList<float> b) =>
        RecommendationMetrics.Cosine(a.Select(x => (double)x).ToArray(), b.Select(x => (double)x).ToArray());

    /// <summary>
    /// Each vector's distance to the centre of the others. A track counted in its own centre looks closer than any
    /// library track would; in a short playlist by a lot. Empty for fewer than 2 vectors.
    /// </summary>
    public static List<double> LeaveOneOutDistances(IReadOnlyList<float[]> vectors)
    {
        // Fewer than 2: there are no other tracks to make a centre from
        if (vectors.Count < 2) return [];
        var sum = Sum(vectors);
        return vectors
            .Select(v =>
            {
                var unit = RecommendationMetrics.Unit(v);
                var others = sum.Select((s, i) => s - unit[i]).ToArray();
                return RecommendationMetrics.Cosine(unit, others);
            })
            .ToList();
    }

    /// <summary>
    /// Equal-count bands over the distances: up to <see cref="MaxBands"/>, with at least
    /// <see cref="MinTracksPerBand"/> distances each, and at least one. Edges are at the quantiles (nearest rank); the
    /// last edge is the largest distance.
    /// </summary>
    public static SpreadBands Bands(IReadOnlyList<double> distances)
    {
        var sorted = distances.Order().ToList();
        var count = Math.Clamp(sorted.Count / MinTracksPerBand, 1, MaxBands);
        var edges = Enumerable.Range(1, count)
            .Select(k => sorted[(int)Math.Ceiling((double)k * sorted.Count / count) - 1])
            .ToList();
        return new SpreadBands(edges);
    }

    /// <summary>
    /// How many of <paramref name="limit"/> picks each band gets: the same share as the playlist's distances in it.
    /// Rounding remainders go to the largest remainders, the core bands first on a tie.
    /// </summary>
    public static List<int> Quotas(SpreadBands bands, IReadOnlyList<double> playlistDistances, int limit)
    {
        var counts = new int[bands.Count];
        foreach (var distance in playlistDistances)
        {
            var band = bands.BandOf(distance);
            if (band >= 0) counts[band]++;
        }

        var total = counts.Sum();
        if (total == 0) counts[0] = total = 1;
        var exact = counts.Select(c => (double)c * limit / total).ToList();
        var quotas = exact.Select(e => (int)Math.Floor(e)).ToList();
        var left = limit - quotas.Sum();
        foreach (var band in exact
                     .Select((e, i) => new BandRemainder(i, e - Math.Floor(e)))
                     .OrderByDescending(r => r.Remainder)
                     .ThenBy(r => r.Band)
                     .Take(left))
            quotas[band.Band]++;
        return quotas;
    }

    private sealed record BandRemainder(int Band, double Remainder);

    private static double[] Sum(IReadOnlyList<float[]> vectors)
    {
        var sum = new double[vectors[0].Length];
        foreach (var vector in vectors)
        {
            var unit = RecommendationMetrics.Unit(vector);
            for (var i = 0; i < sum.Length; i++) sum[i] += unit[i];
        }

        return sum;
    }
}
