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
