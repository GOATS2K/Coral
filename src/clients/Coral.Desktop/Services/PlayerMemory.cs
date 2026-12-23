using System.ComponentModel;
using System.Threading.Channels;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Services;

/// <summary>
/// Saves the music on this computer (<see cref="ResumeStore"/>), so the next start has it back, paused. A queue can have
/// thousands of tracks: it is written when it changes, and in between only the place in it, each <see cref="Step"/>
/// seconds of music and at every pause, seek and track change. A crash loses no more than that.
/// <para>
/// While another device plays (Play on), what was saved here stays: it is this computer's music, not that device's.
/// Used on the UI thread; one loop on the thread pool does all the writing.
/// </para>
/// </summary>
internal sealed class PlayerMemory : IDisposable
{
    /// <summary>Seconds of music between two saves of the place.</summary>
    internal const double Step = 10;

    /// <summary>Quitting waits this long for the last write: a disk that doesn't answer mustn't keep Coral open.</summary>
    private static readonly TimeSpan WriteLimit = TimeSpan.FromSeconds(2);

    private readonly Player _player;
    private readonly ResumeStore _store;
    private readonly Func<string?> _library;
    private readonly Action<Action> _post;
    private readonly Channel<Change> _changes = Channel.CreateUnbounded<Change>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writing;

    private PlayerState? _saved;
    private double _savedPosition;
    private bool _posted;
    private bool _disposed;

    /// <summary>Whole: <paramref name="State"/> replaces the file (null deletes it). Else only the place moved.</summary>
    private sealed record Change(bool Whole, ResumeState? State, ResumePlace? Place);

    /// <param name="library">Whose music it is; null when nobody is signed in.</param>
    /// <param name="post">Runs an action on the UI thread, after what runs there now: one save for a burst of changes.</param>
    public PlayerMemory(Player player, ResumeStore store, Func<string?> library, Action<Action> post)
    {
        _player = player;
        _store = store;
        _library = library;
        _post = post;
        _player.PropertyChanged += OnPlayerChanged;
        _player.QueueChanged += OnChanged;
        _player.Seeked += OnChanged;
        _writing = Task.Run(WriteChanges);
    }

    /// <summary>The Restart button: the version the next start should have, saved with the music.</summary>
    public void ExpectAtNextStart(string version)
    {
        Save();
        _expected = version;
        _changes.Writer.TryWrite(new Change(true, new ResumeState(version, _saved, _library()), null));
    }
    private string? _expected;

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Player.Position))
        {
            if (_player.Remote is null && Math.Abs(_player.Position - _savedPosition) >= Step) SaveSoon();
            return;
        }
        if (e.PropertyName is nameof(Player.Index) or nameof(Player.Paused) or nameof(Player.Shuffle) or nameof(Player.Repeat)
            or nameof(Player.Autoplay) or nameof(Player.Context)) SaveSoon();
    }

    private void OnChanged(object? sender, EventArgs e) => SaveSoon();

    private void SaveSoon()
    {
        if (_posted) return;
        _posted = true;
        _post(() =>
        {
            _posted = false;
            Save();
        });
    }

    private void Save()
    {
        if (_disposed || _player.Remote is not null) return;
        if (_player.Snapshot() is not { Index: { } index } state)
        {
            // Signed out, or nothing left to play.
            _saved = null;
            _changes.Writer.TryWrite(new Change(true, _expected is null ? null : new ResumeState(_expected, null), null));
            return;
        }
        if (_library() is not { } library) return;
        _savedPosition = state.Position;
        var place = new ResumePlace(state.Queue[index].Id, state.Position);
        var change = IsSaved(state) ? new Change(false, null, place) : new Change(true, new ResumeState(_expected, state, library), null);
        _saved = state;
        _changes.Writer.TryWrite(change);
    }

    /// <summary>The file has this queue and these settings: only the place can differ.</summary>
    private bool IsSaved(PlayerState state) =>
        _saved is { } s && s.Shuffle == state.Shuffle && s.Repeat == state.Repeat && s.Autoplay == state.Autoplay && s.Context == state.Context
        && s.Queue.Select(q => q.Id).SequenceEqual(state.Queue.Select(q => q.Id));

    private async Task WriteChanges()
    {
        await foreach (var first in _changes.Reader.ReadAllAsync())
        {
            // Behind on a slow disk: only the newest counts.
            var change = first;
            while (_changes.Reader.TryRead(out var next)) change = next.Whole ? next : change with { Place = next.Place };
            if (change is { Whole: true, State: null }) _store.Forget();
            if (change is { Whole: true, State: { } state }) _store.Save(state);
            if (change.Place is { } place) _store.SavePlace(place);
        }
    }

    /// <summary>Quitting: the place of this moment, and it waits until it is written.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        Save();
        _disposed = true;
        _player.PropertyChanged -= OnPlayerChanged;
        _player.QueueChanged -= OnChanged;
        _player.Seeked -= OnChanged;
        _changes.Writer.TryComplete();
        if (!_writing.Wait(WriteLimit)) Console.Error.WriteLine("[Coral] couldn't save where the music is in time");
    }
}
