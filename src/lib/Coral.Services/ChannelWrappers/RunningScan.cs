namespace Coral.Services.ChannelWrappers;

/// <summary>
/// The scan that runs now, so removing its music folder can stop it. ScanWorker sets it and runs one scan at a time.
/// </summary>
public class RunningScan
{
    private sealed record Scan(Guid LibraryId, CancellationTokenSource Stopped);
    private volatile Scan? _scan;

    /// <summary>Before the scan reads its folder's row: a removal either stops it here, or marked the row before.</summary>
    public CancellationToken Start(Guid libraryId)
    {
        var scan = new Scan(libraryId, new CancellationTokenSource());
        _scan = scan;
        return scan.Stopped.Token;
    }

    public void Stop(Guid libraryId)
    {
        if (_scan is { } scan && scan.LibraryId == libraryId) scan.Stopped.Cancel();
    }
}
