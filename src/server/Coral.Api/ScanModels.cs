using Coral.Services.ChannelWrappers;

namespace Coral.Api;

/// <summary>Where a scan is: queued, listing the folder's files, reading the tracks, or only analysing them.</summary>
public enum ScanPhase
{
    /// <summary>Queued: another scan runs first, or the worker hasn't taken it yet.</summary>
    Waiting,
    /// <summary>Lists the folder's files: FilesFound grows, ExpectedTracks is 0.</summary>
    Listing,
    /// <summary>Reads the tracks: "TracksAdded + TracksUpdated of ExpectedTracks".</summary>
    Reading,
    /// <summary>Every track is saved; it still analyses some.</summary>
    Analysing,
}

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
    /// <summary>The worker took it: it lists the folder (or has listed it).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Started { get; init; }
    /// <summary>Music files found so far while listing; the same files ExpectedTracks counts once listed.</summary>
    public int FilesFound { get; init; }
    public ScanTrigger Trigger { get; init; }
    public ScanPhase Phase => IndexingDone ? ScanPhase.Analysing
        : Counted ? ScanPhase.Reading
        : Started ? ScanPhase.Listing
        : ScanPhase.Waiting;
    /// <summary>Scheduled and file watcher scans: clients hear of them only once their files are counted.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Quiet => Trigger is ScanTrigger.Scheduled or ScanTrigger.FileSystemEvent;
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

    /// <summary>For people who aren't admins. LibraryName stays, empty: apps can't read an answer without it.</summary>
    public ScanJobProgress WithoutPath() => this with { LibraryName = "" };
}

public sealed record ScanProgressDto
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
    /// <summary>Waiting, Listing (FilesFound grows), Reading (ExpectedTracks is known) or Analysing.</summary>
    public required ScanPhase Phase { get; init; }
    /// <summary>Music files found so far while listing.</summary>
    public required int FilesFound { get; init; }
    public required ScanTrigger Trigger { get; init; }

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
        Phase = p.Phase,
        FilesFound = p.FilesFound,
        Trigger = p.Trigger,
    };

    /// <inheritdoc cref="ScanJobProgress.WithoutPath"/>
    public ScanProgressDto WithoutPath() => this with { LibraryName = "" };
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

public sealed record ScanCompleteDto
{
    public required Guid RequestId { get; init; }
    public required string LibraryName { get; init; }
    public required int TracksAdded { get; init; }
    public required int TracksDeleted { get; init; }
    public required int TracksUpdated { get; init; }
    public required int EmbeddingsCompleted { get; init; }
    public required TimeSpan Duration { get; init; }

    /// <inheritdoc cref="ScanJobProgress.WithoutPath"/>
    public ScanCompleteDto WithoutPath() => this with { LibraryName = "" };
}

public sealed record ScanFailedDto
{
    public required Guid RequestId { get; init; }
    public required string LibraryName { get; init; }
    public required string ErrorMessage { get; init; }
    public required TimeSpan Duration { get; init; }

    /// <summary>As <see cref="ScanJobProgress.WithoutPath"/>. The error often names the folder or a file in it, so it goes too.</summary>
    public ScanFailedDto WithoutPath() => this with { LibraryName = "", ErrorMessage = "The scan failed." };
}
