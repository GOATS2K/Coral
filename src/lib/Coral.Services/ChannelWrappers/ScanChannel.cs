using System.Threading.Channels;
using Coral.Database.Models;

namespace Coral.Services.ChannelWrappers;

public interface IScanChannel
{
    /// <summary>
    /// Queues a scan. The listener hears of it first, so the scan shows as waiting before the worker can start it.
    /// </summary>
    ValueTask Queue(ScanJob job, CancellationToken cancellationToken = default);
    ChannelReader<ScanJob> GetReader();
}

/// <summary>Hears of each scan as it is queued (the server's ScanReporter, so clients can show it waits).</summary>
public interface IScanQueueListener
{
    Task Queued(ScanJob job);
}

public record ScanJob(
    MusicLibrary Library,
    ScanType Type = ScanType.Index,     // Type of scan operation
    string? SpecificDirectory = null,   // null = full library scan (for Index type)
    bool Incremental = false,            // For Index type
    Guid? RequestId = null,              // For SignalR progress correlation
    ScanTrigger Trigger = ScanTrigger.Manual,
    List<FileRename>? Renames = null,   // For Rename type
    // Queued by GpuRuntimeService.ReleaseHeldScans before it clears MusicLibrary.ScanHeld: it runs even if the flag is
    // still set when the worker takes it.
    bool ReleasedFromHold = false,
    // Completed when the scan has finished (the tag editor waits for it, so the library shows a save at once)
    TaskCompletionSource? Done = null,
    // For Tagging: the tag editor's work, run here so no scan runs beside it
    Func<CancellationToken, Task>? Work = null
);

public enum ScanType
{
    Index,   // Regular library indexing (full or incremental)
    Rename,  // Handle file renames to preserve metadata
    Regroup, // Group the files without an album name again, after the folder's choice for them changed
    Remove,  // Take a music folder out of Coral (MusicLibrary.Removing)
    Tagging  // The tag editor's work (saves, undo, recovery): never beside a scan
}

public enum ScanTrigger
{
    Manual,          // User-requested via API
    FileSystemEvent, // FileSystemWatcher detected change
    LibraryAdded,    // Initial scan after library registration
    Scheduled        // Periodic scheduled scan
}

public record FileRename(
    string OldPath,
    string NewPath
);

public class ScanChannel : IScanChannel
{
    private readonly Channel<ScanJob> _channel = Channel.CreateUnbounded<ScanJob>();
    private readonly IScanQueueListener? _listener;

    /// <param name="listener">None in the CLI and in tests that only read the channel.</param>
    public ScanChannel(IScanQueueListener? listener = null)
    {
        _listener = listener;
    }

    public async ValueTask Queue(ScanJob job, CancellationToken cancellationToken = default)
    {
        if (_listener != null) await _listener.Queued(job);
        await _channel.Writer.WriteAsync(job, cancellationToken);
    }

    public ChannelReader<ScanJob> GetReader() => _channel.Reader;
}
