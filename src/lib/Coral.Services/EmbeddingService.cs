using Coral.Configuration;
using DuckDB.NET.Data;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

public interface IEmbeddingService
{
    Task InitializeAsync();
    Task InsertEmbeddingAsync(Guid trackId, float[] embedding);
    Task<bool> HasEmbeddingAsync(Guid trackId);
    Task<bool> HasFailedEmbeddingAsync(Guid trackId);
    Task RecordFailedEmbeddingAsync(Guid trackId, string errorMessage);
    Task<HashSet<Guid>> GetAllTrackIdsWithEmbeddingsAsync();
    Task<HashSet<Guid>> GetAllFailedTrackIdsAsync();
    Task DeleteEmbeddingsAsync(IEnumerable<Guid> trackIds);
    Task ClearFailedEmbeddingsAsync(IEnumerable<Guid>? trackIds = null);
    Task<List<(Guid TrackId, double Distance)>> GetSimilarTracksAsync(
        Guid trackId, int limit = 100, double maxDistance = 0.2);
}

/// <summary>The embeddings database can't be used (<see cref="EmbeddingService.Unavailable"/>); the API answers 503.</summary>
public class EmbeddingsUnavailableException() : Exception("Recommendations are unavailable.");

public class EmbeddingService : IEmbeddingService
{
    private readonly string _connectionString;
    private readonly ILogger<EmbeddingService> _logger;

    /// <summary>
    /// Why the embeddings database can't be used (read by the health check), or null when it works. Set by
    /// <see cref="InitializeAsync"/>; while set, no track is analysed, so no inference runs only to be lost.
    /// </summary>
    public static string? Unavailable { get; private set; }

    /// <summary>
    /// One write at a time. Two writes for the same track at once (the same track queued twice) made the second insert
    /// fail with "duplicate key" after both had deleted nothing, and the track was then recorded as failed.
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public EmbeddingService(ILogger<EmbeddingService> logger)
        : this(logger, ApplicationConfiguration.DuckDbEmbeddingsPath)
    {
    }

    /// <summary>For tests: a database file of their own.</summary>
    internal EmbeddingService(ILogger<EmbeddingService> logger, string databasePath)
    {
        _connectionString = $"Data Source={databasePath}";
        _logger = logger;
    }

    private async Task<WriteLock> LockWritesAsync()
    {
        await _writeLock.WaitAsync();
        return new WriteLock(_writeLock);
    }

    private readonly struct WriteLock(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }

    public async Task InitializeAsync()
    {
        try
        {
            await CreateTables();
            Unavailable = null;
        }
        catch (Exception ex)
        {
            // A fixed sentence: health is anonymous, so the path and error stay in the log
            Unavailable = "Recommendations are unavailable: the embeddings database can't be opened. See the server log.";
            _logger.LogError(ex, "The embeddings database can't be opened; no tracks will be analysed");
        }
    }

    /// <summary>Opens the embeddings database, or throws <see cref="EmbeddingsUnavailableException"/> without trying when it can't be used.</summary>
    private DuckDBConnection Connection() =>
        Unavailable == null ? new DuckDBConnection(_connectionString) : throw new EmbeddingsUnavailableException();

    // No extension is loaded: array_cosine_distance is built in. The vss extension only adds HNSW indexes, which
    // aren't made; loading it meant a download into ~/.duckdb, which a read-only container can't write.
    private async Task CreateTables()
    {
        using var connection = new DuckDBConnection(_connectionString);
        await connection.OpenAsync();

        using var command = connection.CreateCommand();

        // Create embeddings table
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS track_embeddings (
                track_id UUID PRIMARY KEY,
                embedding FLOAT[1280],
                created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
            )";
        await command.ExecuteNonQueryAsync();

        // Create failed embeddings table to track tracks that failed inference
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS failed_embeddings (
                track_id UUID PRIMARY KEY,
                error_message VARCHAR,
                failed_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
            )";
        await command.ExecuteNonQueryAsync();

        // Check if we have data
        command.CommandText = "SELECT COUNT(*) FROM track_embeddings";
        var count = (long)(await command.ExecuteScalarAsync() ?? 0L);

        _logger.LogInformation("DuckDB initialized with {Count} embeddings", count);

        // Create HNSW index if we have enough data (>1000 rows recommended)
        // if (count > 1000)
        // {
        //     _logger.LogInformation("Creating HNSW index on {Count} embeddings...", count);
        //     command.CommandText = @"
        //         CREATE INDEX IF NOT EXISTS track_embeddings_hnsw_idx
        //         ON track_embeddings
        //         USING HNSW(embedding)
        //         WITH (metric = 'cosine')";
        //     await command.ExecuteNonQueryAsync();
        //     _logger.LogInformation("HNSW index created successfully");
        // }
        // else if (count > 0)
        // {
        //     _logger.LogInformation(
        //         "Skipping HNSW index creation (need >1000 rows, have {Count})", count);
        // }
    }

    public async Task InsertEmbeddingAsync(Guid trackId, float[] embedding)
    {
        if (embedding.Length != 1280)
            throw new ArgumentException(
                $"Expected 1280-dimensional embedding, got {embedding.Length}");

        using var writeLock = await LockWritesAsync();
        using var connection = Connection();
        await connection.OpenAsync();

        // DuckDB.NET doesn't support array parameters with INSERT OR REPLACE,
        // so we delete first then insert to achieve upsert behavior
        using var deleteCommand = connection.CreateCommand();
        deleteCommand.CommandText = "DELETE FROM track_embeddings WHERE track_id = $1";
        deleteCommand.Parameters.Add(new DuckDBParameter(trackId.ToString()));
        await deleteCommand.ExecuteNonQueryAsync();

        using var insertCommand = connection.CreateCommand();
        insertCommand.CommandText = @"
            INSERT INTO track_embeddings (track_id, embedding, created_at)
            VALUES ($1, $2, CURRENT_TIMESTAMP)";

        insertCommand.Parameters.Add(new DuckDBParameter(trackId.ToString()));
        insertCommand.Parameters.Add(new DuckDBParameter(embedding));

        await insertCommand.ExecuteNonQueryAsync();
    }

    public async Task<bool> HasEmbeddingAsync(Guid trackId)
    {
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();
        command.CommandText = @"
            SELECT COUNT(*) FROM track_embeddings WHERE track_id = $1";
        command.Parameters.Add(new DuckDBParameter(trackId.ToString()));

        var count = (long)(await command.ExecuteScalarAsync() ?? 0L);
        return count > 0;
    }

    public async Task<HashSet<Guid>> GetAllTrackIdsWithEmbeddingsAsync()
    {
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT track_id FROM track_embeddings";

        var trackIds = new HashSet<Guid>();
        using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            trackIds.Add(reader.GetGuid(0));
        }

        return trackIds;
    }

    public async Task DeleteEmbeddingsAsync(IEnumerable<Guid> trackIds)
    {
        var trackIdList = trackIds.ToList();
        if (!trackIdList.Any()) return;

        using var writeLock = await LockWritesAsync();
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();

        // Build the IN clause with parameters
        var parameters = trackIdList.Select((id, i) => $"${i + 1}").ToArray();
        command.CommandText = $@"
            DELETE FROM track_embeddings
            WHERE track_id IN ({string.Join(", ", parameters)})";

        foreach (var (trackId, index) in trackIdList.Select((id, i) => (id, i)))
        {
            command.Parameters.Add(new DuckDBParameter(trackId.ToString()));
        }

        var deletedCount = await command.ExecuteNonQueryAsync();
        if (deletedCount > 0)
        {
            _logger.LogInformation("Deleted {Count} embeddings from DuckDB", deletedCount);
        }
    }

    public async Task<bool> HasFailedEmbeddingAsync(Guid trackId)
    {
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM failed_embeddings WHERE track_id = $1";
        command.Parameters.Add(new DuckDBParameter(trackId.ToString()));

        var count = (long)(await command.ExecuteScalarAsync() ?? 0L);
        return count > 0;
    }

    public async Task RecordFailedEmbeddingAsync(Guid trackId, string errorMessage)
    {
        using var writeLock = await LockWritesAsync();
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();
        command.CommandText = @"
            INSERT OR REPLACE INTO failed_embeddings (track_id, error_message, failed_at)
            VALUES ($1, $2, CURRENT_TIMESTAMP)";

        command.Parameters.Add(new DuckDBParameter(trackId.ToString()));
        command.Parameters.Add(new DuckDBParameter(errorMessage));

        await command.ExecuteNonQueryAsync();
    }

    public async Task<HashSet<Guid>> GetAllFailedTrackIdsAsync()
    {
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT track_id FROM failed_embeddings";

        var trackIds = new HashSet<Guid>();
        using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            trackIds.Add(reader.GetGuid(0));
        }

        return trackIds;
    }

    public async Task ClearFailedEmbeddingsAsync(IEnumerable<Guid>? trackIds = null)
    {
        using var writeLock = await LockWritesAsync();
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();

        if (trackIds == null)
        {
            // Clear all failed embeddings
            command.CommandText = "DELETE FROM failed_embeddings";
            var count = await command.ExecuteNonQueryAsync();
            _logger.LogInformation("Cleared all {Count} failed embeddings", count);
            return;
        }

        var trackIdList = trackIds.ToList();
        if (trackIdList.Count == 0) return;

        // Build the IN clause with parameters
        var parameters = trackIdList.Select((_, i) => $"${i + 1}").ToArray();
        command.CommandText = $"DELETE FROM failed_embeddings WHERE track_id IN ({string.Join(", ", parameters)})";

        foreach (var trackId in trackIdList)
        {
            command.Parameters.Add(new DuckDBParameter(trackId.ToString()));
        }

        var deletedCount = await command.ExecuteNonQueryAsync();
        _logger.LogInformation("Cleared {Count} failed embeddings", deletedCount);
    }

    public async Task<List<(Guid TrackId, double Distance)>> GetSimilarTracksAsync(
        Guid trackId, int limit = 100, double maxDistance = 0.2)
    {
        using var connection = Connection();
        await connection.OpenAsync();

        using var command = connection.CreateCommand();

        // First, get the embedding for the source track
        command.CommandText = @"
            SELECT embedding FROM track_embeddings WHERE track_id = $1";
        command.Parameters.Add(new DuckDBParameter(trackId.ToString()));

        var result = await command.ExecuteScalarAsync();
        if (result == null)
        {
            _logger.LogWarning("No embedding found for track {TrackId}", trackId);
            return new List<(Guid, double)>();
        }

        var sourceEmbedding = result is float[] arr ? arr : ((List<float>)result).ToArray();

        // Find similar tracks using array_cosine_distance
        // Note: If HNSW index exists, DuckDB will use it automatically
        command.CommandText = @"
            SELECT
                track_id,
                array_cosine_distance(embedding, $1::FLOAT[1280]) AS distance
            FROM track_embeddings
            WHERE track_id != $2
            ORDER BY distance ASC
            LIMIT $3";

        command.Parameters.Clear();
        command.Parameters.Add(new DuckDBParameter(sourceEmbedding));
        command.Parameters.Add(new DuckDBParameter(trackId.ToString()));
        command.Parameters.Add(new DuckDBParameter(limit));

        var results = new List<(Guid, double)>();
        using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            var id = reader.GetGuid(0);
            var distance = (double)reader.GetFloat(1);

            // Filter by max distance
            if (distance <= maxDistance)
            {
                results.Add((id, distance));
            }
        }

        return results;
    }
}
