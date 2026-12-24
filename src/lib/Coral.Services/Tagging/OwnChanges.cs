using System.Collections.Concurrent;

namespace Coral.Services.Tagging;

/// <summary>
/// The paths Coral itself just changed (tag writes, renames, covers). The file watcher ignores their events: Coral
/// has updated the library already, and an event replayed late (a rename after its undo) would point a track at a
/// file that is gone, and the next scan would delete the track with its plays, favourites and playlists.
/// </summary>
public class OwnChanges(TimeProvider time)
{
    /// <summary>How long an event for a changed path counts as Coral's own (the watcher's debounce is shorter).</summary>
    public static TimeSpan Window { get; set; } = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _paths = new(StringComparer.Ordinal);

    public void Add(params string[] paths)
    {
        var until = time.GetUtcNow() + Window;
        foreach (var path in paths)
            _paths[Path.GetFullPath(path)] = until;
    }

    /// <summary>Whether an event for this path is Coral's own; old entries are dropped on the way.</summary>
    public bool Contains(string? path)
    {
        if (path == null || _paths.IsEmpty)
            return false;
        var now = time.GetUtcNow();
        foreach (var (key, until) in _paths)
        {
            if (until < now)
                _paths.TryRemove(new KeyValuePair<string, DateTimeOffset>(key, until));
        }
        return _paths.TryGetValue(Path.GetFullPath(path), out var at) && at >= now;
    }
}
