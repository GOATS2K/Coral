using System.Collections.Immutable;

namespace Coral.Services.RemoteControl;

/// <summary>
/// The tracks a device has open now, playing or paused: the current track of every Play on session. The tag editor
/// waits with these files and writes them when <see cref="Freed"/> says they stopped. PlaybackCoordinator is the
/// only writer: it swaps in a new set after each change.
/// </summary>
public class PlayingTracks
{
    private ImmutableHashSet<Guid> _ids = [];

    public bool IsPlaying(Guid trackId) => Volatile.Read(ref _ids).Contains(trackId);

    /// <summary>Tracks no device has open any more.</summary>
    public event Action<IReadOnlyCollection<Guid>>? Freed;

    public void Update(ImmutableHashSet<Guid> now)
    {
        var old = Interlocked.Exchange(ref _ids, now);
        var freed = old.Except(now);
        if (freed.Count > 0)
            Freed?.Invoke(freed);
    }
}
