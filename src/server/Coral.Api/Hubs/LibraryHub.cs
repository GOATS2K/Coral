using System.Security.Claims;
using Coral.Dto.Models;
using Coral.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Coral.Api;

public interface ILibraryHubClient
{
    Task LibraryScanProgress(ScanProgressDto progress);
    Task LibraryScanComplete(ScanCompleteDto scanComplete);
    Task LibraryScanFailed(ScanFailedDto scanFailed);
    /// <summary>A mix's tracklist or state changed.</summary>
    Task MixChanged(Guid trackId);
    /// <summary>The search of a mix is this far.</summary>
    Task MixMoved(Guid trackId, MixProgressDto progress);
}

/// <summary>Only admins get a music folder's path (LibraryName). For everyone else it is empty.</summary>
[Authorize]
public class LibraryHub : Hub<ILibraryHubClient>
{
    private readonly IScanReporter _scanReporter;
    private readonly IUserService _users;
    private readonly LibraryHubAdmins _admins;

    public LibraryHub(IScanReporter scanReporter, IUserService users, LibraryHubAdmins admins)
    {
        _scanReporter = scanReporter;
        _users = users;
        _admins = admins;
    }

    public override async Task OnConnectedAsync()
    {
        if (Guid.TryParse(Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
            await _admins.Connected(Context.ConnectionId, userId, () => _users.IsAdmin(Context.User));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _admins.Disconnected(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Get all active scans. Useful for clients reconnecting to recover scan state.
    /// </summary>
    public async Task<List<ScanJobProgress>> GetActiveScans()
    {
        var admin = await _users.IsAdmin(Context.User);
        return _scanReporter.GetActiveScans().Select(s => admin ? s : s.WithoutPath()).ToList();
    }

    /// <summary>
    /// The scans as LibraryScanProgress sends them, for a client that just connected. A queued scheduled or file watcher
    /// scan stays out, as no event told of it either.
    /// </summary>
    public async Task<List<ScanProgressDto>> GetProgress() => (await GetActiveScans())
        .Where(s => !(s.Quiet && s.Phase == ScanPhase.Waiting))
        .Select(ScanProgressDto.From).ToList();
}
