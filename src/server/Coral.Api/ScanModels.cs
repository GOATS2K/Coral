namespace Coral.Api;

/// <summary>One moment of a scan. Immutable: ScanReporter swaps in a new one for each change.</summary>
public sealed record ScanJobProgress
{
    public required Guid RequestId { get; init; }
    public required Guid LibraryId { get; init; }
    public required string LibraryName { get; init; }
    public int ExpectedTracks { get; init; }
    public int TracksAdded { get; init; }
    public int TracksUpdated { get; init; }
    public int TracksDeleted { get; init; }
    /// <summary>Files in the scan without audio, not indexed (and no longer in ExpectedTracks).</summary>
    public int TracksSkipped { get; init; }
    public int EmbeddingsCompleted { get; init; }
    /// <summary>Embeddings this scan queued; it completes when indexing is done and all of them are.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int EmbeddingsQueued { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IndexingDone { get; init; }
    /// <summary>The files are counted: ExpectedTracks is known.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Counted { get; init; }
    /// <summary>The file watcher started it, for the files it saw change.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FromFileWatcher { get; init; }
    /// <summary>How often the scan has saved new tracks (every 50 folders).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int BatchesSaved { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Completing { get; init; }
    public required DateTime StartedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
    public bool IsFailed { get; init; }
    public string? ErrorMessage { get; init; }
}

public class ScanProgressDto
{
    public required Guid RequestId { get; init; }
    public required string LibraryName { get; init; }
    public required int ExpectedTracks { get; init; }
    public required int TracksAdded { get; init; }
    public required int TracksUpdated { get; init; }
    public required int TracksDeleted { get; init; }
    public required int EmbeddingsCompleted { get; init; }
    /// <summary>
    /// Everything the scan found is saved; it still analyses tracks, which can take hours. The first event with it comes
    /// once the last track is saved.
    /// </summary>
    public required bool IndexingDone { get; init; }
    /// <summary>False until the scan has counted its files: ExpectedTracks is 0 then.</summary>
    public required bool Counted { get; init; }
    /// <summary>The file watcher started it, for the files it saw change; not a scan of a whole folder.</summary>
    public required bool FromFileWatcher { get; init; }
    /// <summary>Goes up when the scan has saved new tracks, which then show in the library.</summary>
    public required int BatchesSaved { get; init; }

    public static ScanProgressDto From(ScanJobProgress p) => new()
    {
        RequestId = p.RequestId,
        LibraryName = p.LibraryName,
        ExpectedTracks = p.ExpectedTracks,
        TracksAdded = p.TracksAdded,
        TracksUpdated = p.TracksUpdated,
        TracksDeleted = p.TracksDeleted,
        EmbeddingsCompleted = p.EmbeddingsCompleted,
        IndexingDone = p.IndexingDone,
        Counted = p.Counted,
        FromFileWatcher = p.FromFileWatcher,
        BatchesSaved = p.BatchesSaved,
    };
}

public class ScanInitiatedDto
{
    public required List<ScanRequestInfo> Scans { get; init; }
}

public class ScanRequestInfo
{
    public required Guid RequestId { get; init; }
    public required Guid LibraryId { get; init; }
    public required string LibraryName { get; init; }
}

public class ScanCompleteDto
{
    public required Guid RequestId { get; init; }
    public required string LibraryName { get; init; }
    public required int TracksAdded { get; init; }
    public required int TracksDeleted { get; init; }
    public required int TracksUpdated { get; init; }
    public required int EmbeddingsCompleted { get; init; }
    public required TimeSpan Duration { get; init; }
}

public class ScanFailedDto
{
    public required Guid RequestId { get; init; }
    public required string LibraryName { get; init; }
    public required string ErrorMessage { get; init; }
    public required TimeSpan Duration { get; init; }
}
