using CliWrap;
using Coral.Dto.EncodingModels;

namespace Coral.Encoders.EncodingModels;

public enum TranscodeStatus
{
    /// <summary>Waiting for a free worker.</summary>
    Queued,
    Running,
    Completed,
    Failed,
    /// <summary>Nobody needed the output any more, or the stream was abandoned.</summary>
    Cancelled
}

public enum TranscodePriority
{
    /// <summary>Someone is listening: streams, and files fetched to play. Always served first.</summary>
    Playback,
    /// <summary>Offline sync. Uses the workers playback leaves free.</summary>
    Background
}

/// <summary>
/// One transcode. After it's created, TranscoderService's state loop is the only writer of Status, Error, Priority,
/// QueueSequence, Owners, Pinned and LastAccessedAt; others only read them.
/// </summary>
public class TranscodingJob
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required TranscodingJobRequest Request { get; init; }

    /// <summary>Where the encoder writes: the job's HLS directory, or the transcode directory.</summary>
    public required string OutputDirectory { get; init; }

    /// <summary>The file the encoder writes, relative to OutputDirectory: the HLS playlist, or a partial file.</summary>
    public required string OutputFile { get; init; }

    /// <summary>What the job delivers: the HLS playlist, or the finished file.</summary>
    public required string ResultPath { get; init; }

    public Command? TranscodingCommand { get; set; }

    /// <summary>A second command fed by the first one's stdout, for encoders that can't write HLS themselves.</summary>
    public Command? PipeCommand { get; set; }

    public TranscodeStatus Status { get; set; } = TranscodeStatus.Queued;
    public string? Error { get; set; }
    public DateTime CreatedAt { get; } = DateTime.UtcNow;

    /// <summary>The lane the job waits in. A background job someone wants to play moves to playback.</summary>
    public TranscodePriority Priority { get; set; }

    /// <summary>When the job joined its lane: lower goes first.</summary>
    public long QueueSequence { get; set; }

    /// <summary>The sync jobs that want this output. The job is cancelled when the last one lets go, unless it's pinned.</summary>
    public HashSet<Guid> Owners { get; } = new();

    /// <summary>Something besides sync jobs needs the output (a stream or a file being fetched), so it's never cancelled for lack of owners.</summary>
    public bool Pinned { get; set; }

    /// <summary>When a client last fetched the job's output. Abandoned stream encodes are stopped.</summary>
    public DateTime LastAccessedAt { get; set; } = DateTime.UtcNow;

    public CancellationTokenSource Cancellation { get; } = new();

    /// <summary>Completes when the job ends: faults if it failed, is cancelled if it was cancelled.</summary>
    public TaskCompletionSource CompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Completion => CompletionSource.Task;
}
