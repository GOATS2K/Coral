using System.Collections.Concurrent;

namespace Coral.Api;

/// <summary>
/// Which library hub connections belong to an admin: only those get a music folder's path in the scan events. Kept in
/// memory, as a scan sends an event for each track. A connection counts as an admin's only once its role is known.
/// </summary>
public class LibraryHubAdmins
{
    /// <param name="IsAdmin">Null until the role is read.</param>
    private sealed record Connection(Guid UserId, bool? IsAdmin);

    private readonly ConcurrentDictionary<string, Connection> _connections = new();

    public IReadOnlyList<string> ConnectionIds => _connections.Where(c => c.Value.IsAdmin == true).Select(c => c.Key).ToList();

    /// <summary>
    /// Adds a connection, then reads its user's role. A <see cref="RoleChanged"/> that comes during the read is newer
    /// and wins.
    /// </summary>
    public async Task Connected(string connectionId, Guid userId, Func<Task<bool>> isAdmin)
    {
        var unknown = new Connection(userId, null);
        _connections[connectionId] = unknown;
        _connections.TryUpdate(connectionId, unknown with { IsAdmin = await isAdmin() }, unknown);
    }

    public void Disconnected(string connectionId) => _connections.TryRemove(connectionId, out _);

    /// <summary>Call after the new role is saved. It applies to the user's open connections.</summary>
    public void RoleChanged(Guid userId, bool isAdmin)
    {
        foreach (var id in _connections.Keys)
        {
            // Again when Connected changed it at the same time. A closed connection stays gone.
            while (_connections.TryGetValue(id, out var current) && current.UserId == userId
                   && !_connections.TryUpdate(id, current with { IsAdmin = isAdmin }, current)) { }
        }
    }
}
