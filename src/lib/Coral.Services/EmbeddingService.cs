using System.Threading.Channels;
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
    /// <summary>The tracks left the library: their analysis is kept where no search finds it.</summary>
    Task SetAsideAsync(IReadOnlyCollection<Guid> trackIds);
    /// <summary>The tracks are in the library again, with their analysis.</summary>
    Task BringBackAsync(IReadOnlyCollection<Guid> trackIds);
    Task ClearFailedEmbeddingsAsync(IEnumerable<Guid>? trackIds = null);
    Task<List<(Guid TrackId, double Distance)>> GetSimilarTracksAsync(
        Guid trackId, int limit = 100, double maxDistance = 0.2);

    /// <summary>
    /// For each seed, what <see cref="GetSimilarTracksAsync"/> returns for it (tracks at the exact same distance
    /// sorted by id), from one scan of the table. Every seed is a key; a seed without an embedding has an empty list.
    /// </summary>
    Task<Dictionary<Guid, List<SimilarTrack>>> GetSimilarTracksForTracksAsync(
        IReadOnlyCollection<Guid> trackIds, int limit = 100, double maxDistance = 0.2);

    /// <summary>
    /// A playlist's search, from one scan: for each seed (given with its vector) what
    /// <see cref="GetSimilarTracksForTracksAsync"/> returns for it, and the distance to <paramref name="centre"/> of
    /// every track within <paramref name="maxDistance"/> of a seed. Keep to about 20 seeds: each seed's vector is copied
    /// into every chunk of rows the scan reads, and 59 seeds overran the 1 GB cap.
    /// </summary>
    Task<SeededSearch> SearchFromVectorsAsync(IReadOnlyDictionary<Guid, float[]> seeds, float[] centre,
        int limit = 100, double maxDistance = 0.2);

    /// <summary>The embeddings of the given tracks. Tracks without one are left out.</summary>
    Task<Dictionary<Guid, float[]>> GetEmbeddingsAsync(IReadOnlyCollection<Guid> trackIds);

    /// <summary>
    /// The cosine distance from <paramref name="point"/> to each of the given tracks, from one scan of the table.
    /// Tracks without an embedding are left out.
    /// </summary>
    Task<Dictionary<Guid, double>> GetDistancesAsync(float[] point, IReadOnlyCollection<Guid> trackIds);

    /// <summary>Stores the track's chroma fingerprint, in place of any older one.</summary>
    Task InsertFingerprintAsync(Guid trackId, Coral.Inference.ChromaFingerprint fingerprint);

    /// <summary>Tracks with an embedding and no fingerprint of <paramref name="version"/>: analysed before fingerprints.</summary>
    Task<List<Guid>> GetTrackIdsWithoutFingerprintAsync(int version);

    /// <summary>Every track with a fingerprint of <paramref name="version"/>.</summary>
    Task<HashSet<Guid>> GetFingerprintedTrackIdsAsync(int version);

    /// <summary>Every fingerprint of <paramref name="version"/>, by track id.</summary>
    Task<List<Coral.Services.Mixes.StoredFingerprint>> GetFingerprintsAsync(int version);
}

/// <summary>A track near a seed, and its cosine distance to it.</summary>
public record SimilarTrack(Guid TrackId, double Distance);

/// <summary>Each seed's nearest tracks, and the distance to a centre point of every track near a seed.</summary>
public record SeededSearch(Dictionary<Guid, List<SimilarTrack>> BySeed, Dictionary<Guid, double> FromCentre);

/// <summary>The embeddings database can't be used (<see cref="EmbeddingService.Unavailable"/>); the API answers 503.</summary>
public class EmbeddingsUnavailableException() : Exception("Recommendations are unavailable.");

public class EmbeddingService : IEmbeddingService, IDisposable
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

    /// <summary>
    /// Kept open from <see cref="InitializeAsync"/> until the app stops. DuckDB closes the database when its last
    /// connection closes, so without it every search opened the file again with an empty buffer pool.
    /// </summary>
    private DuckDBConnection? _keepOpen;

    /// <summary>
    /// How many row slices one batched search runs side by side. 28,000 rows fit in one DuckDB row group, which
    /// DuckDB scans on one thread; 4 slices were the fastest on 8 cores (8 were slower).
    /// </summary>
    internal int Slices { get; init; } = Math.Clamp(Environment.ProcessorCount, 1, 4);

    public EmbeddingService(ILogger<EmbeddingService> logger)
        : this(logger, ApplicationConfiguration.DuckDbEmbeddingsPath)
    {
    }

    /// <summary>
    /// DuckDB's memory cap. Its default is 80% of the machine's memory, and the database now stays open, so the blocks
    /// it has read stay in memory up to this cap. Measured on 28,000 embeddings (a 418 MB file): one playlist search
    /// needs about 500 MB, and two at once went over 1 GB, so searches take turns (<see cref="InTurn{T}"/>).
    /// </summary>
    internal const string MemoryLimit = "1GB";

    /// <summary>For tests: a database file of their own.</summary>
    internal EmbeddingService(ILogger<EmbeddingService> logger, string databasePath, string memoryLimit = MemoryLimit)
    {
        _connectionString = $"Data Source={databasePath};memory_limit={memoryLimit}";
        _logger = logger;
        _fingerprintWriter = WriteFingerprintsAsync();
        _searcher = RunSearchesAsync();
    }

    /// <summary>
    /// Opens an embeddings file to read only (the measuring tool), and keeps it open as the server does, so searches
    /// are timed as on the server. Don't call <see cref="InitializeAsync"/> on it: that creates tables.
    /// </summary>
    public static EmbeddingService OpenReadOnly(ILogger<EmbeddingService> logger, string databasePath)
    {
        var service = new EmbeddingService(logger,
            $"Data Source={databasePath};memory_limit={MemoryLimit};access_mode=READ_ONLY", connectionString: true);
        service._keepOpen = new DuckDBConnection(service._connectionString);
        service._keepOpen.Open();
        return service;
    }

    private EmbeddingService(ILogger<EmbeddingService> logger, string connection, bool connectionString)
    {
        _connectionString = connection;
        _logger = logger;
        _fingerprintWriter = WriteFingerprintsAsync();
        _searcher = RunSearchesAsync();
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
            if (_keepOpen == null)
            {
                _keepOpen = new DuckDBConnection(_connectionString);
                await _keepOpen.OpenAsync();
            }
        }
        catch (Exception ex)
        {
            // A fixed sentence: health is anonymous, so the path and error stay in the log
            Unavailable = "Recommendations are off. Check the server log.";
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

        // Chroma fingerprints for finding tracks in a mix (Coral.Inference.Chroma), about 10 KB a track
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS track_fingerprints (
                track_id UUID PRIMARY KEY,
                version INTEGER NOT NULL,
                frames BLOB NOT NULL
            )";
        await command.ExecuteNonQueryAsync();

        // The same, of tracks that left the library and may come back (TrackMemory)
        command.CommandText = @"
            CREATE TABLE IF NOT EXISTS remembered_embeddings AS FROM track_embeddings LIMIT 0;
            CREATE TABLE IF NOT EXISTS remembered_fingerprints AS FROM track_fingerprints LIMIT 0";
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
        await DeleteFingerprintsAsync(trackIdList);
        if (deletedCount > 0)
        {
            _logger.LogInformation("Deleted {Count} embeddings from DuckDB", deletedCount);
        }
    }

    public async Task SetAsideAsync(IReadOnlyCollection<Guid> trackIds)
    {
        await Move(trackIds, "track_embeddings", "remembered_embeddings", "track_fingerprints", "remembered_fingerprints");
        // A file on an unplugged drive failed because it was away: it gets another try when it is back
        await ClearFailedEmbeddingsAsync(trackIds);
    }

    public Task BringBackAsync(IReadOnlyCollection<Guid> trackIds) =>
        Move(trackIds, "remembered_embeddings", "track_embeddings", "remembered_fingerprints", "track_fingerprints");

    private async Task Move(IReadOnlyCollection<Guid> trackIds, string embeddings, string toEmbeddings, string fingerprints, string toFingerprints)
    {
        if (trackIds.Count == 0) return;
        var which = $"WHERE track_id IN ({string.Join(", ", trackIds.Select(id => $"'{id}'"))})";
        using (await LockWritesAsync())
        {
            using var connection = Connection();
            await connection.OpenAsync();
            await MoveRows(connection, embeddings, toEmbeddings);
        }
        await WriteFingerprints(connection => MoveRows(connection, fingerprints, toFingerprints));

        // A row that is there already is newer (analysed again), and stays
        async Task MoveRows(DuckDBConnection connection, string from, string to)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $@"
                BEGIN;
                INSERT INTO {to} FROM {from} {which} AND track_id NOT IN (SELECT track_id FROM {to});
                DELETE FROM {from} {which};
                COMMIT";
            await command.ExecuteNonQueryAsync();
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
        Guid trackId, int limit = 100, double maxDistance = 0.2) =>
        await InTurn(() => FindSimilarTracks(trackId, limit, maxDistance));

    private async Task<List<(Guid TrackId, double Distance)>> FindSimilarTracks(Guid trackId, int limit, double maxDistance)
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

    public async Task<Dictionary<Guid, List<SimilarTrack>>> GetSimilarTracksForTracksAsync(
        IReadOnlyCollection<Guid> trackIds, int limit = 100, double maxDistance = 0.2)
    {
        var results = trackIds.Distinct().ToDictionary(id => id, _ => new List<SimilarTrack>());
        if (results.Count == 0) return results;

        var (seeds, rowCount) = await OnOwnThread(() => FindSeeds(results.Keys));

        foreach (var missing in results.Keys.Except(seeds.Select(s => s.TrackId)))
            _logger.LogWarning("No embedding found for track {TrackId}", missing);
        if (seeds.Count == 0) return results;

        var search = await InTurn(() => Search(seeds, rowCount, limit, maxDistance, centre: null));
        foreach (var (seed, similar) in search.BySeed)
            results[seed] = similar;
        return results;
    }

    public async Task<SeededSearch> SearchFromVectorsAsync(IReadOnlyDictionary<Guid, float[]> seeds, float[] centre,
        int limit = 100, double maxDistance = 0.2)
    {
        if (seeds.Count == 0) return new SeededSearch(new Dictionary<Guid, List<SimilarTrack>>(), new Dictionary<Guid, double>());
        var rowCount = await OnOwnThread(RowCount);
        return await InTurn(() => Search(seeds.Select(s => new Seed(s.Key, s.Value)).ToList(), rowCount, limit, maxDistance, centre));
    }

    /// <summary>The searches that wait, run one at a time by <see cref="RunSearchesAsync"/>.</summary>
    private readonly Channel<Func<Task>> _searches =
        Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });

    private readonly Task _searcher;

    /// <summary>
    /// Each search holds copies of its seeds' vectors. A few at once (skipping through tracks starts one for each) went
    /// over <see cref="MemoryLimit"/>, and then all of them failed.
    /// </summary>
    private async Task<T> InTurn<T>(Func<Task<T>> search)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_searches.Writer.TryWrite(Run)) throw new ObjectDisposedException(nameof(EmbeddingService));
        return await done.Task;

        async Task Run()
        {
            try
            {
                done.SetResult(await search());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }
    }

    private async Task RunSearchesAsync()
    {
        await Task.Yield();
        await foreach (var search in _searches.Reader.ReadAllAsync()) await search();
    }

    /// <summary>
    /// The scan behind both searches. Each slice keeps every seed's nearest limit + 1 (the seed itself may be one of
    /// them) and, with a centre, the centre distance of the rows within maxDistance of a seed; merged after all end.
    /// </summary>
    private async Task<SeededSearch> Search(List<Seed> seeds, long rowCount, int limit, double maxDistance,
        float[]? centre)
    {
        var sliceSize = Math.Max(1, (rowCount + Slices - 1) / Slices);
        var slices = await Task.WhenAll(Enumerable.Range(0, Slices)
            .Select(i => OnOwnThread(() =>
                SearchSlice(seeds, limit + 1, i * sliceSize, (i + 1) * sliceSize, centre, maxDistance))));

        var bySeed = new Dictionary<Guid, List<SimilarTrack>>();
        foreach (var (seed, index) in seeds.Select((s, i) => (s.TrackId, i)))
        {
            bySeed[seed] = slices
                .SelectMany(slice => slice[index])
                .Where(t => t.TrackId != seed)
                .OrderBy(t => t.Distance)
                .ThenBy(t => t.TrackId)
                .Take(limit)
                .Where(t => t.Distance <= maxDistance)
                .ToList();
        }

        var fromCentre = centre == null
            ? new Dictionary<Guid, double>()
            : slices.SelectMany(slice => slice[seeds.Count]).DistinctBy(t => t.TrackId)
                .ToDictionary(t => t.TrackId, t => t.Distance);
        return new SeededSearch(bySeed, fromCentre);
    }

    public async Task<Dictionary<Guid, float[]>> GetEmbeddingsAsync(IReadOnlyCollection<Guid> trackIds)
    {
        var ids = trackIds.Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, float[]>();
        var found = await OnOwnThread(() => FindSeeds(ids));
        return found.Seeds.ToDictionary(s => s.TrackId, s => s.Embedding);
    }

    public async Task<Dictionary<Guid, double>> GetDistancesAsync(float[] point, IReadOnlyCollection<Guid> trackIds)
    {
        var wanted = trackIds.ToHashSet();
        if (wanted.Count == 0) return new Dictionary<Guid, double>();
        return await OnOwnThread(() =>
        {
            using var connection = Connection();
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                WITH point AS (SELECT $1::FLOAT[1280] AS p)
                SELECT track_id, array_cosine_distance(embedding, p) FROM track_embeddings, point";
            command.Parameters.Add(new DuckDBParameter(point));
            var result = new Dictionary<Guid, double>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetGuid(0);
                if (wanted.Contains(id) && !reader.IsDBNull(1)) result[id] = reader.GetFloat(1);
            }

            return result;
        });
    }

    /// <summary>
    /// One pass over the rows with rowid in [from, to): every seed's distance per row, and per seed the nearest
    /// <paramref name="keep"/> as (track, distance) pairs. Indexed like <paramref name="seeds"/>; with a
    /// <paramref name="centre"/>, one more entry: the centre distance of every row within maxDistance of a seed.
    /// </summary>
    private List<SimilarTrack>[] SearchSlice(List<Seed> seeds, int keep, long from, long to, float[]? centre,
        double maxDistance)
    {
        // The seeds' vectors in a one-row table: a vector parameter cast inside the distance was cast again for every
        // row, which made the scan four times slower
        var vectors = string.Join(", ", seeds.Select((_, k) => $"${k + 1}::FLOAT[1280] AS s{k}"));
        var distances = string.Join(", ", seeds.Select((_, k) => $"array_cosine_distance(e.embedding, s{k}) AS d{k}"));
        var nearest = string.Join(", ", seeds.Select((_, k) => $"min_by({{'t': track_id, 'd': d{k}}}, d{k}, {keep})"));
        if (centre != null)
        {
            // One more column, the centre, at index seeds.Count; kept only for rows near a seed
            var near = seeds.Count == 1 ? "d0" : $"least({string.Join(", ", seeds.Select((_, k) => $"d{k}"))})";
            vectors += $", ${seeds.Count + 1}::FLOAT[1280] AS c";
            distances += ", array_cosine_distance(e.embedding, c) AS dc";
            nearest += $", list({{'t': track_id, 'd': dc}}) FILTER (WHERE {near} <= " +
                       $"{maxDistance.ToString(System.Globalization.CultureInfo.InvariantCulture)})";
        }

        using var connection = Connection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $@"
            WITH seeds AS (SELECT {vectors}),
            scored AS (
                SELECT e.track_id, {distances}
                FROM track_embeddings e, seeds
                WHERE e.rowid >= {from} AND e.rowid < {to}),
            nearest AS (SELECT [{nearest}] AS lists FROM scored),
            per_seed AS (SELECT unnest(range(len(lists))) AS k, unnest(lists) AS l FROM nearest)
            SELECT k, unnest(l, recursive := true) FROM per_seed";
        foreach (var seed in seeds)
            command.Parameters.Add(new DuckDBParameter(seed.Embedding));
        if (centre != null)
            command.Parameters.Add(new DuckDBParameter(centre));

        var result = Enumerable.Range(0, seeds.Count + (centre != null ? 1 : 0))
            .Select(_ => new List<SimilarTrack>()).ToArray();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (reader.IsDBNull(1)) continue;
            result[reader.GetInt64(0)].Add(new SimilarTrack(reader.GetGuid(1), reader.GetFloat(2)));
        }

        return result;
    }

    /// <summary>The seeds that have a vector, and how far the row ids go (for the slices).</summary>
    private SeedRows FindSeeds(IReadOnlyCollection<Guid> trackIds)
    {
        using var connection = Connection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT track_id, embedding FROM track_embeddings WHERE track_id IN ({Placeholders(trackIds.Count, 1)})";
        foreach (var id in trackIds)
            command.Parameters.Add(new DuckDBParameter(id.ToString()));
        var seeds = new List<Seed>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var value = reader.GetValue(1);
                seeds.Add(new Seed(reader.GetGuid(0), value is float[] arr ? arr : ((List<float>)value).ToArray()));
            }
        }

        return new SeedRows(seeds, RowCount());
    }

    /// <summary>How far the row ids go, for the slices.</summary>
    private long RowCount()
    {
        using var connection = Connection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT coalesce(max(rowid) + 1, 0) FROM track_embeddings";
        return Convert.ToInt64(command.ExecuteScalar());
    }

    /// <summary>A change to the fingerprints table, and the caller waiting for it.</summary>
    private sealed record FingerprintWrite(Func<DuckDBConnection, Task> Work, TaskCompletionSource Done);

    /// <summary>
    /// Changes to the fingerprints table, made one at a time by <see cref="WriteFingerprintsAsync"/>. Two upserts of the
    /// same track at once failed on its key, and with more at once DuckDB failed with an internal error ("Could not
    /// find node in column segment tree").
    /// </summary>
    private readonly Channel<FingerprintWrite> _fingerprintWrites =
        Channel.CreateUnbounded<FingerprintWrite>(new UnboundedChannelOptions { SingleReader = true });

    private readonly Task _fingerprintWriter;

    public Task InsertFingerprintAsync(Guid trackId, Coral.Inference.ChromaFingerprint fingerprint) =>
        WriteFingerprints(async connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO track_fingerprints (track_id, version, frames) VALUES ($1, $2, $3)";
            command.Parameters.Add(new DuckDBParameter(trackId.ToString()));
            command.Parameters.Add(new DuckDBParameter(fingerprint.Version));
            command.Parameters.Add(new DuckDBParameter(fingerprint.Frames));
            await command.ExecuteNonQueryAsync();
        });

    private Task DeleteFingerprintsAsync(IReadOnlyList<Guid> trackIds) =>
        WriteFingerprints(async connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM track_fingerprints WHERE track_id IN ({Placeholders(trackIds.Count, 1)})";
            foreach (var id in trackIds) command.Parameters.Add(new DuckDBParameter(id.ToString()));
            await command.ExecuteNonQueryAsync();
        });

    private async Task WriteFingerprints(Func<DuckDBConnection, Task> work)
    {
        var write = new FingerprintWrite(work, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        if (!_fingerprintWrites.Writer.TryWrite(write)) throw new ObjectDisposedException(nameof(EmbeddingService));
        await write.Done.Task;
    }

    private async Task WriteFingerprintsAsync()
    {
        await Task.Yield();
        await foreach (var write in _fingerprintWrites.Reader.ReadAllAsync())
        {
            try
            {
                using var connection = Connection();
                await connection.OpenAsync();
                await write.Work(connection);
                write.Done.SetResult();
            }
            catch (Exception ex)
            {
                write.Done.SetException(ex);
            }
        }
    }

    public Task<List<Guid>> GetTrackIdsWithoutFingerprintAsync(int version) => OnOwnThread(() =>
    {
        using var connection = Connection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
            SELECT e.track_id FROM track_embeddings e
            LEFT JOIN track_fingerprints f ON f.track_id = e.track_id
            WHERE f.track_id IS NULL OR f.version <> $1
            ORDER BY e.track_id";
        command.Parameters.Add(new DuckDBParameter(version));
        using var reader = command.ExecuteReader();
        var ids = new List<Guid>();
        while (reader.Read()) ids.Add(reader.GetGuid(0));
        return ids;
    });

    public Task<HashSet<Guid>> GetFingerprintedTrackIdsAsync(int version) => OnOwnThread(() =>
    {
        using var connection = Connection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT track_id FROM track_fingerprints WHERE version = $1";
        command.Parameters.Add(new DuckDBParameter(version));
        using var reader = command.ExecuteReader();
        var ids = new HashSet<Guid>();
        while (reader.Read()) ids.Add(reader.GetGuid(0));
        return ids;
    });

    public Task<List<Coral.Services.Mixes.StoredFingerprint>> GetFingerprintsAsync(int version) => OnOwnThread(() =>
    {
        using var connection = Connection();
        connection.Open();
        using var command = connection.CreateCommand();
        // Sorted below: with ORDER BY, DuckDB sorts the frames too, and from about 6,000 tracks on that is over its memory
        // limit. Streaming, so the result never has to fit in it either.
        command.UseStreamingMode = true;
        command.CommandText = "SELECT track_id, frames FROM track_fingerprints WHERE version = $1";
        command.Parameters.Add(new DuckDBParameter(version));
        using var reader = command.ExecuteReader();
        var fingerprints = new List<Coral.Services.Mixes.StoredFingerprint>();
        while (reader.Read())
        {
            using var blob = reader.GetStream(1);
            using var bytes = new MemoryStream();
            blob.CopyTo(bytes);
            fingerprints.Add(new Coral.Services.Mixes.StoredFingerprint(reader.GetGuid(0), bytes.ToArray()));
        }
        fingerprints.Sort((a, b) => a.TrackId.CompareTo(b.TrackId));
        return fingerprints;
    });

    private record SeedRows(List<Seed> Seeds, long RowCount);

    private record Seed(Guid TrackId, float[] Embedding);

    /// <summary>
    /// Runs blocking DuckDB work on a thread of its own. DuckDB.NET's async methods run synchronously, so awaiting
    /// them held a thread pool thread (one the server also needs for transcoding) for the whole query, and the slices
    /// ran one after another.
    /// </summary>
    private static Task<T> OnOwnThread<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static string Placeholders(int count, int first) =>
        string.Join(", ", Enumerable.Range(first, count).Select(i => $"${i}"));

    public void Dispose()
    {
        _fingerprintWrites.Writer.TryComplete();
        _searches.Writer.TryComplete();
        Task.WaitAll(_fingerprintWriter, _searcher);
        _keepOpen?.Dispose();
        _keepOpen = null;
    }
}
