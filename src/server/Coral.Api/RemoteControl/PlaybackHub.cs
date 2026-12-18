using System.Security.Claims;
using Coral.Dto.Auth;
using Coral.Dto.RemoteControl;
using Coral.Services;
using Coral.Services.RemoteControl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Coral.Api.RemoteControl;

/// <summary>
/// Remote control ("Play on"), at /hubs/playback: see docs/plans/remote-control-api.md. Every connection belongs to a
/// signed-in device; a user only sees and controls their own devices. Refusals come back as hub errors whose message
/// is a code: NoActivePlayer, DeviceOffline, CannotPlay, NotRegistered.
/// </summary>
[Authorize]
public class PlaybackHub : Hub
{
    private readonly PlaybackCoordinator _coordinator;
    private readonly ILibraryService _library;

    public PlaybackHub(PlaybackCoordinator coordinator, ILibraryService library)
    {
        _coordinator = coordinator;
        _library = library;
    }

    private Guid UserId => Guid.Parse(Context.User!.FindFirst(ClaimTypes.NameIdentifier)!.Value);
    private Guid DeviceId => Guid.Parse(Context.User!.FindFirst(AuthConstants.ClaimTypes.DeviceId)!.Value);

    public override async Task OnConnectedAsync()
    {
        if (!Guid.TryParse(Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)
            || !Guid.TryParse(Context.User?.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value, out var deviceId))
        {
            Context.Abort();
            return;
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, PlaybackCoordinator.UserGroup(userId));
        await Groups.AddToGroupAsync(Context.ConnectionId, PlaybackCoordinator.DeviceGroup(deviceId));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Guid.TryParse(Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)
            && Guid.TryParse(Context.User?.FindFirst(AuthConstants.ClaimTypes.DeviceId)?.Value, out var deviceId))
        {
            var connectionId = Context.ConnectionId;
            await _coordinator.Run((now, sessions) => sessions.Disconnect(userId, deviceId, connectionId, now));
        }
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Call on every (re)connect. Returns the user's devices, the playback state and the queue.</summary>
    public async Task<PlaybackSnapshotDto> Register(bool canPlay, bool supportsVolume)
    {
        var (userId, deviceId, connectionId) = (UserId, DeviceId, Context.ConnectionId);
        var known = await _coordinator.KnownDevices(userId);
        var result = await _coordinator.Run(
            (now, sessions) => sessions.Register(userId, deviceId, connectionId, canPlay, supportsVolume, known, now),
            r => r.Messages);
        return result.Snapshot;
    }

    /// <summary>The active player (or a device about to become it), when its queue changes.</summary>
    public async Task ReportQueue(List<QueueItemReportDto> items)
    {
        var (userId, deviceId) = (UserId, DeviceId);
        var resolved = await Resolve(items);
        await Call(() => _coordinator.Run((now, sessions) => sessions.ReportQueue(userId, deviceId, resolved, now)));
    }

    /// <summary>The active player, on every change and every ~10 s while playing.</summary>
    public async Task ReportState(PlaybackStateReportDto state)
    {
        var (userId, deviceId) = (UserId, DeviceId);
        var interlude = state.Interlude == null ? null : (await Resolve([state.Interlude])).Single();
        await Call(() => _coordinator.Run((now, sessions) => sessions.ReportState(userId, deviceId, state, interlude, now)));
    }

    /// <summary>A command for the active player, from any of the user's devices.</summary>
    public async Task Command(PlaybackCommandDto command)
    {
        var userId = UserId;
        var routed = await WithTracks(command);
        await Call(() => _coordinator.Run((now, sessions) => sessions.Command(userId, routed, now)));
    }

    /// <summary>The player gets the tracks' details with commands that add tracks, in TrackIds order.</summary>
    private async Task<PlaybackCommandDto> WithTracks(PlaybackCommandDto command)
    {
        if (command.TrackIds is not { Count: > 0 } trackIds)
            return command with { Tracks = null };
        var tracks = await _library.GetTracksById(trackIds);
        return command with { Tracks = trackIds.Where(tracks.ContainsKey).Select(id => tracks[id]).ToList() };
    }

    /// <summary>"Play on" a device; the current player keeps playing until the target has started.</summary>
    public async Task Transfer(Guid deviceId, bool play)
    {
        var userId = UserId;
        await Call(() => _coordinator.Run((now, sessions) => sessions.Transfer(userId, deviceId, play, now)));
    }

    /// <summary>The transfer target can't start, e.g. a browser tab nobody has clicked (NeedsUserGesture).</summary>
    public async Task DeclineTakeOver(PlaybackProblemReason reason)
    {
        var (userId, deviceId) = (UserId, DeviceId);
        await _coordinator.Run((now, sessions) => sessions.DeclineTakeOver(userId, deviceId, reason, now));
    }

    /// <summary>This device couldn't play a track (TrackId), or anything in a request (TrackId null).</summary>
    public async Task ReportProblem(PlaybackProblemDto problem)
    {
        var (userId, deviceId) = (UserId, DeviceId);
        await _coordinator.Run((_, sessions) => sessions.ReportProblem(userId, deviceId, problem));
    }

    private async Task<List<QueueItemDto>> Resolve(List<QueueItemReportDto> items)
    {
        var tracks = await _library.GetTracksById(items.Select(i => i.TrackId));
        return items
            .Select(i => new QueueItemDto(i.ItemId, i.TrackId, i.Auto, i.PlaylistId, tracks.GetValueOrDefault(i.TrackId), i.SeedTrackId))
            .ToList();
    }

    private static async Task Call(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (PlaybackRequestException e)
        {
            throw new HubException(e.Code);
        }
    }
}
