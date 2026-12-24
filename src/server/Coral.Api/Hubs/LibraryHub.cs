using Microsoft.AspNetCore.SignalR;

namespace Coral.Api;

public interface ILibraryHubClient
{
    Task LibraryScanProgress(ScanProgressDto progress);
    Task LibraryScanComplete(ScanCompleteDto scanComplete);
    Task LibraryScanFailed(ScanFailedDto scanFailed);
    /// <summary>A mix's tracklist or state changed.</summary>
    Task MixChanged(Guid trackId);
}

public class LibraryHub : Hub<ILibraryHubClient>
{
    private readonly IScanReporter _scanReporter;

    public LibraryHub(IScanReporter scanReporter)
    {
        _scanReporter = scanReporter;
    }

    /// <summary>
    /// Get all active scans. Useful for clients reconnecting to recover scan state.
    /// </summary>
    public List<ScanJobProgress> GetActiveScans()
    {
        return _scanReporter.GetActiveScans();
    }

    /// <summary>
    /// The scans as LibraryScanProgress sends them, for a client that just connected. A queued scheduled or file watcher
    /// scan stays out, as no event told of it either.
    /// </summary>
    public List<ScanProgressDto> GetProgress() => _scanReporter.GetActiveScans()
        .Where(s => !(s.Quiet && s.Phase == ScanPhase.Waiting))
        .Select(ScanProgressDto.From).ToList();
}
