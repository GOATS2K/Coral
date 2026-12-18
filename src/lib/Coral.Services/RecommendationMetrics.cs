namespace Coral.Services;

/// <summary>A track with the playlist it belongs to and its place in some space (embedding or mood).</summary>
public sealed record LabelledPoint(Guid TrackId, int Label, double[] Vector);

/// <summary>How many tracks a classifier put in the right playlist.</summary>
public sealed record ClassifierResult(int Correct, int Total)
{
    public double Accuracy => Total == 0 ? 0 : (double)Correct / Total;
}

/// <summary>The maths of the measuring tool (coral measure-recommendations). Pure, so it can be tested.</summary>
public static class RecommendationMetrics
{
    /// <summary>The share of runs whose hidden track was in the first <paramref name="k"/> picks. Null: not picked.</summary>
    public static double Recall(IReadOnlyCollection<int?> ranks, int k) =>
        ranks.Count == 0 ? 0 : (double)ranks.Count(r => r < k) / ranks.Count;

    /// <summary>The <paramref name="p"/> percentile (0 to 1, nearest rank). 0 for none.</summary>
    public static double Percentile(IReadOnlyCollection<double> values, double p)
    {
        if (values.Count == 0) return 0;
        var sorted = values.Order().ToList();
        var index = Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[index];
    }

    /// <summary>
    /// Leave-one-out nearest centre: each point goes to the label whose centre (mean of its points) is nearest, its
    /// own label's centre made without it. A label left with no other point can't be chosen for it.
    /// </summary>
    public static ClassifierResult NearestCentreAccuracy(IReadOnlyList<LabelledPoint> points,
        Func<double[], double[], double> distance)
    {
        if (points.Count == 0) return new ClassifierResult(0, 0);
        var dimensions = points[0].Vector.Length;
        var sums = new Dictionary<int, double[]>();
        var counts = new Dictionary<int, int>();
        foreach (var point in points)
        {
            if (!sums.TryGetValue(point.Label, out var sum)) sums[point.Label] = sum = new double[dimensions];
            for (var i = 0; i < dimensions; i++) sum[i] += point.Vector[i];
            counts[point.Label] = counts.GetValueOrDefault(point.Label) + 1;
        }

        var correct = 0;
        foreach (var point in points)
        {
            var best = -1;
            var bestDistance = double.MaxValue;
            foreach (var (label, sum) in sums)
            {
                var own = label == point.Label;
                var n = counts[label] - (own ? 1 : 0);
                if (n == 0) continue;
                var centre = sum.Select((s, i) => (s - (own ? point.Vector[i] : 0)) / n).ToArray();
                var d = distance(point.Vector, centre);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = label;
                }
            }

            if (best == point.Label) correct++;
        }

        return new ClassifierResult(correct, points.Count);
    }

    public static double Cosine(double[] a, double[] b)
    {
        double dot = 0, aa = 0, bb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            aa += a[i] * a[i];
            bb += b[i] * b[i];
        }

        return aa > 0 && bb > 0 ? 1 - dot / Math.Sqrt(aa * bb) : 1;
    }

    public static double Euclidean(double[] a, double[] b) =>
        Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());

    /// <summary>The vector scaled to length 1 (all zeros stays zeros), so a mean of embeddings weighs each alike.</summary>
    public static double[] Unit(IReadOnlyList<float> vector)
    {
        var length = Math.Sqrt(vector.Sum(x => (double)x * x));
        return vector.Select(x => length > 0 ? x / length : 0).ToArray();
    }
}
