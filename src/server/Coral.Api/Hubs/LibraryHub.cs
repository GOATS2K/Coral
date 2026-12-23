using Microsoft.AspNetCore.SignalR;

namespace Coral.Api;

public interface ILibraryHubClient
{
    Task LibraryScanProgress(ScanProgressDto progress);
    Task LibraryScanComplete(ScanCompleteDto scanComplete);
    Task LibraryScanFailed(ScanFailedDto scanFailed);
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

    /// <summary>The running scans as LibraryScanProgress sends them, for a client that just connected.</summary>
    public List<ScanProgressDto> GetProgress() => _scanReporter.GetActiveScans().Select(ScanProgressDto.From).ToList();
}
