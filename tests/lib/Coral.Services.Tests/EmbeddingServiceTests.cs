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
}
