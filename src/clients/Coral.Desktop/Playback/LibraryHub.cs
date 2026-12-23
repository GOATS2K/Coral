using Microsoft.AspNetCore.SignalR.Client;

namespace Coral.Desktop.Playback;

/// <summary>The library hub (/hubs/library), client side: tells when the server's library changed.</summary>
public interface ILibraryHub : IAsyncDisposable
{
    /// <summary>
    /// Connects and stays connected. <paramref name="changed"/> runs on a thread-pool thread when a scan has saved what
    /// it found, when a scan is complete (key, BPM and mood too), and when the connection is back after it was down: a
    /// scan may have finished unheard.
    /// </summary>
    Task Start(Action changed, CancellationToken ct = default);
}

/// <summary>LibraryScanProgress, the part used here. IndexingDone: the scan saved everything it found (false from an older server).</summary>
internal sealed record ScanProgress(Guid RequestId, bool IndexingDone);

/// <inheritdoc cref="ILibraryHub"/>
/// <param name="local">The library on this computer, as for <see cref="SignalRPlaybackHub"/>.</param>
public sealed class SignalRLibraryHub(Uri server, Func<Task<string?>> token, Services.ThisComputer? local = null) : ILibraryHub
{
    private HubConnection? _connection;

    public async Task Start(Action changed, CancellationToken ct = default)
    {
        var connection = _connection = HubConnections.Build(new Uri(server, "hubs/library"), token, local);
        // Every event after the scan's last save has IndexingDone, one per analysed track: only the first is news.
        // SignalR runs a connection's handlers one after another.
        var indexed = new HashSet<Guid>();
        connection.On<ScanProgress>("LibraryScanProgress", p =>
        {
            if (p.IndexingDone && indexed.Add(p.RequestId)) changed();
        });
        connection.On<object>("LibraryScanComplete", _ => changed());
        connection.Reconnected += _ =>
        {
            changed();
            return Task.CompletedTask;
        };
        if (await HubConnections.Start(connection, "library hub", ct) > 0) changed();
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is { } c) await c.DisposeAsync();
    }
}
