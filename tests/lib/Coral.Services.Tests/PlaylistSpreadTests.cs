using Xunit;

namespace Coral.Services.Tests;

public class PlaylistSpreadTests
{
    /// <summary>A unit vector at <paramref name="degrees"/> in the plane of the first two axes, padded to 4 values.</summary>
    private static float[] At(double degrees, float length = 1)
    {
        var radians = degrees * Math.PI / 180;
        return [(float)(Math.Cos(radians) * length), (float)(Math.Sin(radians) * length), 0, 0];
    }

    [Fact]
    public void Centre_MeanOfUnitVectors()
    {
        var centre = PlaylistSpread.Centre([At(0), At(90, length: 5)]);

        Assert.Equal(0.5, centre[0], 5);
        Assert.Equal(0.5, centre[1], 5);
    }

    [Fact]
    public void CosineDistance_OrthogonalIsOne_SameIsZero()
    {
        Assert.Equal(1, PlaylistSpread.CosineDistance(At(0), At(90)), 5);
        Assert.Equal(0, PlaylistSpread.CosineDistance(At(30), At(30, length: 3)), 5);
    }

    [Fact]
    public void LeaveOneOutDistances_FartherThanWithTheTrackInItsCentre()
    {
        float[][] vectors = [At(0), At(10), At(20), At(60)];
        var centre = PlaylistSpread.Centre(vectors);

        var distances = PlaylistSpread.LeaveOneOutDistances(vectors);

        for (var i = 0; i < vectors.Length; i++)
            Assert.True(distances[i] > PlaylistSpread.CosineDistance(vectors[i], centre));
        Assert.Equal(distances.Max(), distances[3]);
    }

    [Fact]
    public void LeaveOneOutDistances_FewerThanTwo_Empty()
    {
        Assert.Empty(PlaylistSpread.LeaveOneOutDistances([]));
        Assert.Empty(PlaylistSpread.LeaveOneOutDistances([At(0)]));
    }

    [Fact]
    public void Bands_QuartilesUpToTheFarthest()
    {
        double[] distances = [0.08, 0.01, 0.02, 0.03, 0.04, 0.05, 0.06, 0.07, 0.30, 0.25];

        var bands = PlaylistSpread.Bands(distances);

        // 10 sorted: nearest rank at 3, 5, 8 and 10
        Assert.Equal([0.03, 0.05, 0.08, 0.30], bands.UpperEdges);
        Assert.Equal(0.30, bands.Limit);
        Assert.Equal(0, bands.BandOf(0));
        Assert.Equal(2, bands.BandOf(0.07));
        Assert.Equal(3, bands.BandOf(0.29));
        Assert.Equal(-1, bands.BandOf(0.31));
    }

    [Theory]
    [InlineData(20, 4)]
    [InlineData(8, 4)]
    [InlineData(6, 3)]
    [InlineData(3, 1)]
    [InlineData(2, 1)]
    public void Bands_ShortPlaylistHasFewer(int tracks, int bands)
    {
        var distances = Enumerable.Range(1, tracks).Select(i => i / 100.0).ToList();

        Assert.Equal(bands, PlaylistSpread.Bands(distances).Count);
    }

    [Fact]
    public void From_OneTrack_NoSpread()
    {
        Assert.Null(PlaylistSpread.From([At(0)]));
        Assert.NotNull(PlaylistSpread.From([At(0), At(5)]));
    }

    [Fact]
    public void From_CoreAndOutliers_LimitIsTheFarthestOutlier()
    {
        var vectors = Enumerable.Range(0, 20).Select(i => At(i * 0.5)).Append(At(40)).Append(At(-25)).ToList();

        var spread = PlaylistSpread.From(vectors)!;

        Assert.Equal(spread.PlaylistDistances.Max(), spread.Bands.Limit);
        Assert.Equal(spread.PlaylistDistances[20], spread.Bands.Limit);
        Assert.True(spread.Bands.UpperEdges[2] < spread.PlaylistDistances[21]);
    }

    [Fact]
    public void ChooseSeeds_SameNumberFromEachBand_EdgeFirst()
    {
        // 40 core tracks and 4 outliers: the outliers make most of the edge band
        var vectors = Enumerable.Range(0, 40).Select(i => At(i * 0.25)).Concat([At(40), At(45), At(-30), At(-35)]).ToList();
        var ids = vectors.Select(_ => Guid.NewGuid()).ToList();
        var spread = PlaylistSpread.From(vectors)!;

        for (var seed = 0; seed < 20; seed++)
        {
            var seeds = PlaylistSpread.ChooseSeeds(ids, spread, 10, new Random(seed));

            Assert.Equal(10, seeds.Distinct().Count());
            var perBand = seeds.Select(id => spread.Bands.BandOf(spread.PlaylistDistances[ids.IndexOf(id)]))
                .GroupBy(b => b).ToDictionary(g => g.Key, g => g.Count());
            // 10 over 4 bands: 3, 3, 2, 2 from the edge in
            Assert.Equal(3, perBand[3]);
            Assert.Equal(3, perBand[2]);
            Assert.Equal(2, perBand[1]);
            Assert.Equal(2, perBand[0]);
        }

        Assert.Equal(PlaylistSpread.ChooseSeeds(ids, spread, 10, new Random(4)),
            PlaylistSpread.ChooseSeeds(ids, spread, 10, new Random(4)));
    }

    [Fact]
    public void ChooseSeeds_FewTracksOrNoSpread()
    {
        var ids = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToList();

        Assert.Equal(ids.Take(8), PlaylistSpread.ChooseSeeds(ids.Take(8).ToList(), null, 20, new Random(1)));
        var drawn = PlaylistSpread.ChooseSeeds(ids, null, 20, new Random(1));
        Assert.Equal(20, drawn.Distinct().Count());
        Assert.All(drawn, id => Assert.Contains(id, ids));
    }

    [Fact]
    public void Quotas_SameShareAsThePlaylist_CoreFirstOnRounding()
    {
        var distances = Enumerable.Range(1, 8).Select(i => i / 100.0).ToList();
        var bands = PlaylistSpread.Bands(distances);

        Assert.Equal([13, 13, 12, 12], PlaylistSpread.Quotas(bands, distances, 50));
        Assert.Equal([3, 2, 2, 2], PlaylistSpread.Quotas(bands, distances, 9));
    }

    [Fact]
    public void Quotas_UnevenBands_FollowTheCounts()
    {
        // Ties at the edge put 6 of 8 distances in the first band
        double[] distances = [0.01, 0.01, 0.01, 0.01, 0.01, 0.01, 0.02, 0.03];
        var bands = PlaylistSpread.Bands(distances);

        var quotas = PlaylistSpread.Quotas(bands, distances, 40);

        Assert.Equal(40, quotas.Sum());
        Assert.Equal(30, quotas[0]);
    }
}
