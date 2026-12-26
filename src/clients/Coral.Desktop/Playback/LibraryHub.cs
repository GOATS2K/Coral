using Microsoft.AspNetCore.SignalR.Client;

namespace Coral.Desktop.Playback;

/// <summary>The library hub (/hubs/library), client side: tells when the server's library changed.</summary>
public interface ILibraryHub : IAsyncDisposable
{
    /// <summary>Connects and stays connected.</summary>
    Task Start(ILibraryHubEvents events, CancellationToken ct = default);
}

/// <summary>What the library hub tells. Raised on a thread-pool thread.</summary>
public interface ILibraryHubEvents
{
    /// <summary>
    /// A scan has saved what it found, a scan is complete (key, BPM and mood too), or the connection is back after it
    /// was down: a scan may have finished unheard.
    /// </summary>
    void LibraryChanged();
    /// <summary>Connected: the scans that run now. The ones known before are gone if they aren't here.</summary>
    void ScansRunning(IReadOnlyList<ScanProgress> scans);
    void ScanMoved(ScanProgress scan);
    /// <summary>Complete or failed.</summary>
    void ScanEnded(Guid requestId);
    /// <summary>A mix's tracklist or state changed.</summary>
    void MixChanged(Guid trackId);
    /// <summary>The search of a mix is this far.</summary>
    void MixMoved(Guid trackId, Api.MixProgressDto progress);
}

/// <summary>LibraryScanProgress, the part used here (the server's ScanProgressDto has the meanings).</summary>
/// <param name="Phase">Null from a server older than the phases: then Counted tells if it lists or reads.</param>
public sealed record ScanProgress(Guid RequestId, bool IndexingDone = false, bool Counted = false, bool FromFileWatcher = false,
    int ExpectedTracks = 0, int TracksAdded = 0, int TracksUpdated = 0, int BatchesSaved = 0,
    Api.ScanPhase? Phase = null, int FilesFound = 0, Api.ScanTrigger? Trigger = null)
{
    /// <summary>A folder's scan as api/music-folders answers it.</summary>
    public static ScanProgress From(Api.ScanJobProgress s) => new(s.RequestId,
        IndexingDone: s.Phase == Api.ScanPhase.Analysing,
        // An older server lists a scan in music-folders only once it is counted
        Counted: s.Phase is null or Api.ScanPhase.Reading or Api.ScanPhase.Analysing,
        FromFileWatcher: s.Trigger == Api.ScanTrigger.FileSystemEvent,
        ExpectedTracks: s.ExpectedTracks, TracksAdded: s.TracksAdded, TracksUpdated: s.TracksUpdated,
        Phase: s.Phase, FilesFound: s.FilesFound ?? 0, Trigger: s.Trigger);
}

/// <summary>LibraryScanComplete and LibraryScanFailed, the part used here.</summary>
internal sealed record ScanEnd(Guid RequestId);

/// <inheritdoc cref="ILibraryHub"/>
/// <param name="local">The library on this computer, as for <see cref="SignalRPlaybackHub"/>.</param>
public sealed class SignalRLibraryHub(Uri server, Func<Task<string?>> token, Services.ThisComputer? local = null) : ILibraryHub
{
    private HubConnection? _connection;

    public async Task Start(ILibraryHubEvents events, CancellationToken ct = default)
    {
        var connection = _connection = HubConnections.Build(new Uri(server, "hubs/library"), token, local);
        // Every event after the scan's last save has IndexingDone, one per analysed track: only the first is news.
        // SignalR runs a connection's handlers one after another.
        var indexed = new HashSet<Guid>();
        connection.On<ScanProgress>("LibraryScanProgress", p =>
        {
            events.ScanMoved(p);
            if (p.IndexingDone && indexed.Add(p.RequestId)) events.LibraryChanged();
        });
        connection.On<ScanEnd>("LibraryScanComplete", e =>
        {
            events.ScanEnded(e.RequestId);
            events.LibraryChanged();
        });
        connection.On<Guid>("MixChanged", events.MixChanged);
        connection.On<Guid, Api.MixProgressDto>("MixMoved", events.MixMoved);
        connection.On<ScanEnd>("LibraryScanFailed", e => events.ScanEnded(e.RequestId));
        // Can't fail: SignalR awaits this, and TellRunning logs its own failure.
        connection.Reconnected += async _ =>
        {
            events.LibraryChanged();
            await TellRunning();
        };
        if (await HubConnections.Start(connection, "library hub", ct) > 0) events.LibraryChanged();
        await TellRunning();

        async Task TellRunning()
        {
            try
            {
                events.ScansRunning(await connection.InvokeAsync<List<ScanProgress>>("GetProgress", ct));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The connection dropped again, or an older server: no scan to show.
                Console.Error.WriteLine($"[Coral] library hub: the running scans: {e.Message}");
                events.ScansRunning([]);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is { } c) await c.DisposeAsync();
    }
}
