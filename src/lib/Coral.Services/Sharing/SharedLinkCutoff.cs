using System.Collections.Concurrent;

namespace Coral.Services.Sharing;

/// <summary>
/// Stops the requests that are running when a link is disabled (a zip can take minutes). A request takes its token
/// before it looks the link up: one that starts beside Disable is stopped, or finds the link disabled.
/// </summary>
public class SharedLinkCutoff
{
    private record Requests(string LinkToken, bool Downloads);

    private readonly ConcurrentDictionary<Requests, CancellationTokenSource> _running = new();

    public CancellationToken For(string linkToken, bool download) =>
        _running.GetOrAdd(new Requests(linkToken, download), _ => new CancellationTokenSource()).Token;

    /// <summary>No link has this token: nothing to keep.</summary>
    public void Forget(string linkToken)
    {
        _running.TryRemove(new Requests(linkToken, false), out _);
        _running.TryRemove(new Requests(linkToken, true), out _);
    }

    public void StopAll(string linkToken)
    {
        Stop(new Requests(linkToken, false));
        StopDownloads(linkToken);
    }

    public void StopDownloads(string linkToken) => Stop(new Requests(linkToken, true));

    private void Stop(Requests requests)
    {
        if (_running.TryRemove(requests, out var source))
            source.Cancel();
    }
}
