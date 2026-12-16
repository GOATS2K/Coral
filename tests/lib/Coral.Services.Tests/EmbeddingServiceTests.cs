using Coral.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Coral.Services.Tests;

public class EmbeddingServiceTests : IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"coral-embeddings-{Guid.NewGuid():N}.db");
    private EmbeddingService _service = null!;

    public async Task InitializeAsync()
    {
        _service = new EmbeddingService(NullLogger<EmbeddingService>.Instance, _databasePath);
        await _service.InitializeAsync();
    }

    public Task DisposeAsync()
    {
        _service.Dispose();
        foreach (var file in new[] { _databasePath, _databasePath + ".wal" })
            if (File.Exists(file)) File.Delete(file);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task InsertEmbedding_SameTrackTwiceAtOnce_BothSucceed()
    {
        // The same track queued twice: both jobs insert at the same moment. Before writes were serialised, the second
        // failed with "duplicate key" (reproduced on every such pair).
        var tracks = Enumerable.Range(0, 50).Select(_ => Guid.NewGuid()).ToArray();
        var embedding = Enumerable.Range(0, 1280).Select(i => (float)i).ToArray();

        await Task.WhenAll(tracks.SelectMany(id => new[]
        {
            Task.Run(() => _service.InsertEmbeddingAsync(id, embedding)),
            Task.Run(() => _service.InsertEmbeddingAsync(id, embedding)),
        }));

        var stored = await _service.GetAllTrackIdsWithEmbeddingsAsync();
        Assert.Equal(tracks.ToHashSet(), stored);
    }

    [Fact]
    public async Task InsertEmbedding_ReplacesTheTracksPreviousEmbedding()
    {
        var track = Guid.NewGuid();
        await _service.InsertEmbeddingAsync(track, Enumerable.Repeat(1f, 1280).ToArray());
        await _service.InsertEmbeddingAsync(track, Enumerable.Repeat(2f, 1280).ToArray());

        Assert.Equal([track], await _service.GetAllTrackIdsWithEmbeddingsAsync());
    }

    private static float[] Near(Random random) =>
        Enumerable.Range(0, 1280).Select(_ => 1f + (float)(random.NextDouble() - 0.5)).ToArray();

    [Fact]
    public async Task GetSimilarTracksForTracks_SameAsOneSearchPerSeed()
    {
        // 300 tracks around one base vector (distances spread around 0.04 to 0.08), 30 far ones
        var random = new Random(7);
        var tracks = Enumerable.Range(0, 330).Select(_ => Guid.NewGuid()).ToList();
        for (var i = 0; i < tracks.Count; i++)
        {
            var vector = i < 300
                ? Near(random)
                : Enumerable.Range(0, 1280).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray();
            await _service.InsertEmbeddingAsync(tracks[i], vector);
        }

        var seeds = tracks.Take(8).Append(tracks[310]).Append(Guid.NewGuid()).ToList(); // a far one, one with none
        var batched = new EmbeddingService(NullLogger<EmbeddingService>.Instance, _databasePath) { Slices = 3 };

        var all = await batched.GetSimilarTracksForTracksAsync(seeds, limit: 20, maxDistance: 0.07);

        Assert.Equal(seeds.ToHashSet(), all.Keys.ToHashSet());
        foreach (var seed in seeds)
        {
            var one = await _service.GetSimilarTracksAsync(seed, limit: 20, maxDistance: 0.07);
            Assert.Equal(one.Select(t => new SimilarTrack(t.TrackId, t.Distance)), all[seed]);
        }

        // The distance cut leaves some lists shorter than the limit, and the far seed with none
        Assert.Contains(seeds.Take(8), seed => all[seed].Count is > 0 and < 20);
        Assert.Empty(all[tracks[310]]);
        Assert.Empty(all[seeds[^1]]);
    }

    [Fact]
    public async Task GetSimilarTracksForTracks_SameDistanceSortedById()
    {
        var random = new Random(3);
        var seed = Guid.NewGuid();
        await _service.InsertEmbeddingAsync(seed, Near(random));
        var twin = Near(random);
        var twins = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        foreach (var id in twins)
            await _service.InsertEmbeddingAsync(id, twin);

        var all = await _service.GetSimilarTracksForTracksAsync([seed]);

        Assert.Equal(twins.Order(), all[seed].Select(t => t.TrackId));
    }
}
