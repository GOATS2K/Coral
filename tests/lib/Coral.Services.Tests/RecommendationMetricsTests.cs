using Xunit;

namespace Coral.Services.Tests;

public class RecommendationMetricsTests
{
    [Fact]
    public void Recall_ShareInTheFirstK()
    {
        int?[] ranks = [0, 9, 10, 49, null];

        Assert.Equal(0.4, RecommendationMetrics.Recall(ranks, 10), 5);
        Assert.Equal(0.8, RecommendationMetrics.Recall(ranks, 50), 5);
        Assert.Equal(0, RecommendationMetrics.Recall([], 10));
    }

    [Fact]
    public void Percentile_NearestRank()
    {
        double[] values = [5, 1, 4, 2, 3];

        Assert.Equal(1, RecommendationMetrics.Percentile(values, 0.2));
        Assert.Equal(3, RecommendationMetrics.Percentile(values, 0.5));
        Assert.Equal(5, RecommendationMetrics.Percentile(values, 1));
        Assert.Equal(0, RecommendationMetrics.Percentile([], 0.5));
    }

    private static List<LabelledPoint> Clusters(int perCluster, params double[][] centres)
    {
        var random = new Random(3);
        return centres
            .SelectMany((centre, label) => Enumerable.Range(0, perCluster).Select(_ => new LabelledPoint(
                Guid.NewGuid(), label, centre.Select(c => c + (random.NextDouble() - 0.5) * 0.2).ToArray())))
            .ToList();
    }

    [Fact]
    public void NearestCentreAccuracy_ClearClusters_AllRight()
    {
        var points = Clusters(10, [0, 0], [5, 0], [0, 5]);

        var result = RecommendationMetrics.NearestCentreAccuracy(points, RecommendationMetrics.Euclidean);

        Assert.Equal(new ClassifierResult(30, 30), result);
        Assert.Equal(1, result.Accuracy);
    }

    [Fact]
    public void NearestCentreAccuracy_TrackInsideAnotherCluster_Wrong()
    {
        var points = Clusters(10, [0, 0], [5, 0]);
        points.Add(new LabelledPoint(Guid.NewGuid(), 0, [5, 0.05]));

        var result = RecommendationMetrics.NearestCentreAccuracy(points, RecommendationMetrics.Euclidean);

        Assert.Equal(new ClassifierResult(20, 21), result);
    }

    [Fact]
    public void NearestCentreAccuracy_LeavesTheTrackOutOfItsOwnCentre()
    {
        // Label 0 is one point far from everything: with itself in its centre it would be right
        List<LabelledPoint> points =
        [
            new(Guid.NewGuid(), 0, [100, 0]),
            new(Guid.NewGuid(), 1, [0, 0]),
            new(Guid.NewGuid(), 1, [1, 0]),
        ];

        Assert.Equal(new ClassifierResult(2, 3),
            RecommendationMetrics.NearestCentreAccuracy(points, RecommendationMetrics.Euclidean));
    }

    [Fact]
    public void Cosine_IgnoresLength()
    {
        Assert.Equal(0, RecommendationMetrics.Cosine([1, 1], [3, 3]), 5);
        Assert.Equal(1, RecommendationMetrics.Cosine([1, 0], [0, 2]), 5);
        Assert.Equal([0.6, 0.8], RecommendationMetrics.Unit([3f, 4f]));
    }
}
