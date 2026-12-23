using Coral.Desktop.Api;

namespace Coral.Desktop.Playback;

/// <summary>
/// The Tracks page's queues: a shuffle of the library from the server, or the list from a row on. The queue starts
/// with the first 50 tracks, then holds up to 500 after the playing one, topped up as they play. So Play on takes
/// about 30 hours along when the queue moves to another device, and the library never goes into the queue whole.
/// Runs on the UI thread, as the Player does.
/// </summary>
public sealed class LibraryQueue
{
    /// <summary>Tracks after the playing one.</summary>
    public const int Ahead = 500;
    /// <summary>Fewer than this ahead: top up.</summary>
    public const int Low = 450;
    public const int First = 50;
    private const int Page = 200;

    private static readonly PlaybackContext Context = new(PlaybackContextKind.Tracks, Guid.Empty);

    private readonly Player _player;
    private readonly Func<ICoralApi?> _api;
    private Source? _source;
    private bool _filling;
    /// <summary>Counts the starts, so a fill for another device stops when another play begins.</summary>
    private int _started;

    public LibraryQueue(Player player, Func<ICoralApi?> api)
    {
        _player = player;
        _api = api;
        _player.QueueChanged += (_, _) => _ = Fill();
    }

    /// <summary>The next tracks, at most the limit; empty at the end.</summary>
    private delegate Task<IReadOnlyList<SimpleTrackDto>> Next(int limit);

    /// <summary>LastId: the last entry this source added. When it leaves the queue, the queue isn't this source's any more.</summary>
    private sealed record Source(Next Next, Guid LastId);

    /// <summary>
    /// The server's shuffle for a Find text (empty: the library without long and hidden tracks), from a new seed.
    /// <paramref name="skip"/>: a track already playing, left out.
    /// </summary>
    private Next ServerShuffle(string find, Guid? skip = null)
    {
        Guid? seed = null;
        Guid? cursor = null;
        var done = false;
        return async limit =>
        {
            while (!done && _api() is { } a)
            {
                var r = await a.Shuffle(seed, cursor, find, limit);
                seed = r.Seed;
                if (r.Tracks.Count > 0) cursor = r.Tracks[^1].Id;
                done = r.Tracks.Count < limit;
                var tracks = r.Tracks.Where(t => t.Id != skip).ToList();
                if (tracks.Count > 0) return tracks;
            }
            return [];
        };
    }

    /// <summary>Shuffle: the library (empty Find), or exactly the tracks Find shows. A new order each time.</summary>
    public async Task Shuffle(string find)
    {
        // Another play while the first tracks load wins: this one doesn't start. A play replaces the whole queue,
        // so its first entry is new; a track change or an added track keeps it.
        _source = null;
        var before = _player.Queue.FirstOrDefault()?.Id;
        var next = ServerShuffle(find.Trim());
        var tracks = await next(First);
        if (tracks.Count == 0 || _player.Queue.FirstOrDefault()?.Id != before) return;
        _player.Shuffle = false;
        Begin(tracks, next);
    }

    /// <summary>
    /// Plays the list from <paramref name="index"/> on, in its sort and Find: <paramref name="loaded"/> (the rows from
    /// there that are loaded) first, then the next pages from the server. With shuffle on, the clicked track plays
    /// first, then the server's shuffle for this Find text, through the whole list.
    /// </summary>
    public void PlayList(IReadOnlyList<SimpleTrackDto> loaded, int index, int total, TrackSort sort, string find)
    {
        var tracks = loaded.Take(First).ToList();
        if (tracks.Count == 0) return;
        var q = find.Trim();
        if (_player.Shuffle)
        {
            Begin([tracks[0]], ServerShuffle(q, tracks[0].Id));
            return;
        }
        var offset = index + tracks.Count;
        Begin(tracks, async limit =>
        {
            if (offset >= total || _api() is not { } a) return [];
            var r = await a.TrackPage(sort, q, offset, limit);
            offset += r.Tracks.Count;
            if (r.Tracks.Count == 0) total = offset;
            return r.Tracks;
        });
    }

    private void Begin(IReadOnlyList<SimpleTrackDto> tracks, Next next)
    {
        _source = null;
        var run = ++_started;
        _player.Play(tracks.Select(t => new QueueItem(t, null)).ToList(), 0, Context);
        if (_player.Remote is not null)
        {
            _ = FillRemote(next, run);
            return;
        }
        if (_player.Queue.Count == 0) return;
        _source = new Source(next, _player.Queue[^1].Id);
        _ = Fill();
    }

    private int Left() => _player.Index is { } i ? _player.Queue.Skip(i + 1).Count(q => !q.Auto) : 0;

    /// <summary>The queue is still this source's: its last entry is there (another play replaces the queue).</summary>
    private bool Owns(Next next) =>
        _source is { } now && ReferenceEquals(now.Next, next) && _player.Queue.Any(q => q.Id == now.LastId);

    /// <summary>Tops the queue up to 500 ahead, while this computer plays it.</summary>
    private async Task Fill()
    {
        if (_source is not { } s || _filling || _player.Remote is not null) return;
        if (!Owns(s.Next))
        {
            _source = null;
            return;
        }
        if (Left() >= Low) return;
        _filling = true;
        try
        {
            while (Left() < Ahead)
            {
                var tracks = await s.Next(Math.Min(Page, Ahead - Left()));
                // Checked after every answer: a play started while it loaded has its own queue.
                if (!Owns(s.Next))
                {
                    if (_source is { } now && ReferenceEquals(now.Next, s.Next)) _source = null;
                    return;
                }
                if (tracks.Count == 0)
                {
                    _source = null;
                    return;
                }
                var ids = _player.Enqueue(tracks.Select(t => new QueueItem(t, null)).ToList());
                if (ids.Count > 0) _source = _source! with { LastId = ids[^1] };
            }
        }
        catch (CoralApiException e)
        {
            // The next track change tries again.
            Console.Error.WriteLine($"[Coral] Tracks: couldn't load the next tracks: {e.Message}");
        }
        finally
        {
            _filling = false;
            // A new source began while this one loaded: fill it now.
            if (_source is { } next && !ReferenceEquals(next.Next, s.Next)) _ = Fill();
        }
    }

    /// <summary>
    /// Playing on another device: send it the next 450 once, so it has 500 like a queue started here. The Tracks
    /// context comes back from the hub some time after the command, so another play there ends this only once that
    /// context has been seen and then changed.
    /// </summary>
    private async Task FillRemote(Next next, int run)
    {
        var seen = _player.Context?.Kind == PlaybackContextKind.Tracks;
        var replaced = false;
        void ContextChanged(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(Player.Context)) return;
            if (_player.Context?.Kind == PlaybackContextKind.Tracks) seen = true;
            else if (seen) replaced = true;
        }
        _player.PropertyChanged += ContextChanged;
        try
        {
            for (var sent = First; sent < Ahead;)
            {
                var tracks = await next(Math.Min(Page, Ahead - sent));
                if (tracks.Count == 0 || run != _started || replaced) return;
                _player.Enqueue(tracks.Select(t => new QueueItem(t, null)).ToList());
                sent += tracks.Count;
            }
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] Tracks: couldn't send the next tracks: {e.Message}");
        }
        finally
        {
            _player.PropertyChanged -= ContextChanged;
        }
    }
}
