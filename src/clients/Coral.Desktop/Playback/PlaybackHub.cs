using Coral.Desktop.Api;
using Microsoft.AspNetCore.SignalR.Client;

namespace Coral.Desktop.Playback;

/// <summary>What the server pushes on /hubs/playback. Raised on a thread-pool thread.</summary>
public interface IPlaybackHubEvents
{
    void DevicesChanged(IReadOnlyList<PlaybackDeviceDto> devices);
    void StateChanged(PlaybackStateDto state);
    void QueueChanged(PlaybackQueueDto queue);
    void ExecuteCommand(PlaybackCommandDto command);
    void TakeOver(TakeOverDto takeOver);
    void Stop();
    void TransferFailed(TransferFailedDto failure);
    void Problem(PlaybackProblemDto problem);
    /// <summary>Connected again after a drop: register again.</summary>
    void Reconnected();
    /// <summary>The connection is down (null error: closed on purpose).</summary>
    void Disconnected(Exception? error);
}

/// <summary>The playback hub, client side (docs/plans/remote-control-api.md, "Hub methods").</summary>
public interface IPlaybackHub : IAsyncDisposable
{
    Task Start(IPlaybackHubEvents events, CancellationToken ct = default);
    Task<PlaybackSnapshotDto> Register(bool canPlay, bool supportsVolume);
    Task ReportState(PlaybackStateReportDto state);
    Task ReportQueue(IReadOnlyList<QueueItemReportDto> items);
    Task Command(PlaybackCommandDto command);
    Task Transfer(Guid deviceId, bool play);
    Task DeclineTakeOver(PlaybackProblemReason reason);
    Task ReportProblem(PlaybackProblemDto problem);
}

/// <summary>SignalR over WebSockets, signed in with the API's bearer token; reconnects on its own.</summary>
/// <param name="local">
/// The library on this computer: requests go through its handler, and WebSockets connect in-process (or to the Coral
/// server on the same data folder). Null: a server over the network.
/// </param>
public sealed class SignalRPlaybackHub(Uri server, Func<Task<string?>> token, Services.ThisComputer? local = null) : IPlaybackHub
{
    private HubConnection? _connection;

    /// <summary>For tests: the transports to use (null: SignalR picks, WebSockets first).</summary>
    internal Microsoft.AspNetCore.Http.Connections.HttpTransportType? Transports { get; init; }

    /// <summary>How hub messages are read and written; tests read hub frames with the same setup.</summary>
    internal static void Json(Microsoft.AspNetCore.SignalR.JsonHubProtocolOptions o) =>
        o.PayloadSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;

    public async Task Start(IPlaybackHubEvents events, CancellationToken ct = default)
    {
        var connection = HubConnections.Build(new Uri(server, "hubs/playback"), token, local, Transports);
        connection.On<List<PlaybackDeviceDto>>("DevicesChanged", events.DevicesChanged);
        connection.On<PlaybackStateDto>("StateChanged", events.StateChanged);
        connection.On<PlaybackQueueDto>("QueueChanged", events.QueueChanged);
        connection.On<PlaybackCommandDto>("ExecuteCommand", events.ExecuteCommand);
        connection.On<TakeOverDto>("TakeOver", events.TakeOver);
        connection.On("Stop", events.Stop);
        connection.On<TransferFailedDto>("TransferFailed", events.TransferFailed);
        connection.On<PlaybackProblemDto>("Problem", events.Problem);
        connection.Reconnected += _ =>
        {
            events.Reconnected();
            return Task.CompletedTask;
        };
        connection.Reconnecting += e =>
        {
            events.Disconnected(e);
            return Task.CompletedTask;
        };
        connection.Closed += e =>
        {
            events.Disconnected(e);
            return Task.CompletedTask;
        };
        _connection = connection;
        await HubConnections.Start(connection, "playback hub", ct);
    }

    private HubConnection Connection => _connection ?? throw new InvalidOperationException("Start the hub first.");

    public Task<PlaybackSnapshotDto> Register(bool canPlay, bool supportsVolume) =>
        Connection.InvokeAsync<PlaybackSnapshotDto>("Register", canPlay, supportsVolume);

    public Task ReportState(PlaybackStateReportDto state) => Connection.InvokeAsync("ReportState", state);
    public Task ReportQueue(IReadOnlyList<QueueItemReportDto> items) => Connection.InvokeAsync("ReportQueue", items);
    public Task Command(PlaybackCommandDto command) => Connection.InvokeAsync("Command", command);
    public Task Transfer(Guid deviceId, bool play) => Connection.InvokeAsync("Transfer", deviceId, play);
    public Task DeclineTakeOver(PlaybackProblemReason reason) => Connection.InvokeAsync("DeclineTakeOver", reason);
    public Task ReportProblem(PlaybackProblemDto problem) => Connection.InvokeAsync("ReportProblem", problem);

    public async ValueTask DisposeAsync()
    {
        if (_connection is { } c) await c.DisposeAsync();
    }
}
