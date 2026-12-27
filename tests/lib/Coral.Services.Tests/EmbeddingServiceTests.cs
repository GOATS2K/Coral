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

    [Fact]
    public async Task SetAside_NoSearchFindsIt_AndItComesBackTheSame()
    {
        var (gone, stays) = (Guid.NewGuid(), Guid.NewGuid());
        var embedding = Enumerable.Range(0, 1280).Select(i => (float)i).ToArray();
        await _service.InsertEmbeddingAsync(gone, embedding);
        await _service.InsertEmbeddingAsync(stays, embedding);
        await _service.InsertFingerprintAsync(gone, new Coral.Inference.ChromaFingerprint([1, 2, 3], 1));
        await _service.RecordFailedEmbeddingAsync(gone, "its drive was away");

        await _service.SetAsideAsync([gone]);
        await _service.SetAsideAsync([gone]);
        Assert.Equal([stays], await _service.GetAllTrackIdsWithEmbeddingsAsync());
        Assert.Empty(await _service.GetFingerprintedTrackIdsAsync(1));
        Assert.False(await _service.HasFailedEmbeddingAsync(gone));

        await _service.BringBackAsync([gone]);
        await _service.BringBackAsync([gone]);
        Assert.Equal(embedding, (await _service.GetEmbeddingsAsync([gone]))[gone]);
        Assert.Equal([gone], await _service.GetFingerprintedTrackIdsAsync(1));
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

    [Fact]
    public async Task ManySearchesAtOnce_StayWithinDuckDbsMemory()
    {
        // As a playlist and the tracks the user skips through. Before they took turns, some failed with "Out of Memory"
        using (var connection = new DuckDB.NET.Data.DuckDBConnection($"Data Source={_databasePath};memory_limit={EmbeddingService.MemoryLimit}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO track_embeddings
                SELECT uuid(), list_transform(range(1280), x -> (1 + random() * 2 + i * 0)::FLOAT)::FLOAT[1280], now() FROM range(8192) t(i)
                """;
            command.ExecuteNonQuery();
        }
        var service = new EmbeddingService(NullLogger<EmbeddingService>.Instance, _databasePath) { Slices = 4 };
        var seeds = (await service.GetAllTrackIdsWithEmbeddingsAsync()).Take(20).ToList();

        var found = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => service.GetSimilarTracksForTracksAsync(seeds))));

        Assert.All(found, f => Assert.All(f.Values, similar => Assert.NotEmpty(similar)));
    }

    private static Coral.Inference.ChromaFingerprint Fingerprint(byte value, int version = Coral.Inference.Chroma.Version) =>
        new(Enumerable.Repeat(value, 12 * 800).ToArray(), version);

    [Fact]
    public async Task Fingerprints_AreStoredReplacedAndRead()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await _service.InsertFingerprintAsync(a, Fingerprint(1));
        await _service.InsertFingerprintAsync(a, Fingerprint(2));
        await _service.InsertFingerprintAsync(b, Fingerprint(3));

        var stored = (await _service.GetFingerprintsAsync(Coral.Inference.Chroma.Version)).ToDictionary(f => f.TrackId);
        Assert.Equal(2, stored.Count);
        Assert.All(stored[a].Frames, v => Assert.Equal(2, v));
        Assert.Equal(12 * 800, stored[b].Frames.Length);
    }

    [Fact]
    public async Task ABigLibrarysFingerprints_AreReadWithinDuckDbsMemory()
    {
        // 30,000 tracks of 5 minutes, about 290 MB. DuckDB sorting them failed with "Out of Memory" from about 6,000 on
        const int tracks = 30_000;
        const int bytes = 303 * 32;
        using (var connection = new DuckDB.NET.Data.DuckDBConnection($"Data Source={_databasePath};memory_limit={EmbeddingService.MemoryLimit}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            for (var from = 0; from < tracks; from += 5_000)
            {
                // Hashes, as frames: DuckDB can't make them smaller
                command.CommandText = $"""
                    INSERT INTO track_fingerprints
                    SELECT uuid(), {Coral.Inference.Chroma.Version}, unhex(array_to_string([sha256(i || '-' || k) for k in range(303)], ''))
                    FROM range({from}, {from + 5_000}) t(i)
                    """;
                command.ExecuteNonQuery();
            }
        }

        var stored = await _service.GetFingerprintsAsync(Coral.Inference.Chroma.Version);

        Assert.Equal(tracks, stored.Count);
        Assert.All(stored, f => Assert.Equal(bytes, f.Frames.Length));
        Assert.Equal(stored.Select(f => f.TrackId).Order(), stored.Select(f => f.TrackId));
    }

    [Fact]
    public async Task TracksWithoutFingerprint_AreThoseWithAnEmbeddingAndNoneOfThisVersion()
    {
        var none = Guid.NewGuid();
        var old = Guid.NewGuid();
        var current = Guid.NewGuid();
        var embedding = Enumerable.Repeat(1f, 1280).ToArray();
        foreach (var id in new[] { none, old, current }) await _service.InsertEmbeddingAsync(id, embedding);
        await _service.InsertFingerprintAsync(old, Fingerprint(1, version: 0));
        await _service.InsertFingerprintAsync(current, Fingerprint(1));

        var missing = await _service.GetTrackIdsWithoutFingerprintAsync(Coral.Inference.Chroma.Version);

        Assert.Equal(new[] { none, old }.Order(), missing.Order());
        Assert.Single(await _service.GetFingerprintsAsync(Coral.Inference.Chroma.Version));
    }

    [Fact]
    public async Task DeletingEmbeddings_DeletesTheFingerprints()
    {
        var track = Guid.NewGuid();
        await _service.InsertEmbeddingAsync(track, Enumerable.Repeat(1f, 1280).ToArray());
        await _service.InsertFingerprintAsync(track, Fingerprint(1));

        await _service.DeleteEmbeddingsAsync([track]);

        Assert.Empty(await _service.GetFingerprintsAsync(Coral.Inference.Chroma.Version));
    }

    [Fact]
    public async Task InsertFingerprint_SameTrackTwiceAtOnce_BothSucceed()
    {
        // The analysis and the fingerprint worker may store the same track at the same moment
        var tracks = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToArray();
        await Task.WhenAll(tracks.SelectMany(id => new[]
        {
            Task.Run(() => _service.InsertFingerprintAsync(id, Fingerprint(1))),
            Task.Run(() => _service.InsertFingerprintAsync(id, Fingerprint(2))),
        }));
        Assert.Equal(tracks.Length, (await _service.GetFingerprintsAsync(Coral.Inference.Chroma.Version)).Count);
    }
}
