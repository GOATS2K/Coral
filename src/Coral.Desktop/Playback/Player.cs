using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;

namespace Coral.Desktop.Playback;

/// <summary>One entry in the play queue.</summary>
/// <param name="Auto">Played by autoplay from More like this, not queued by the user: the queue lists leave it out.</param>
/// <param name="Playlist">The user playlist it was played from: plays are logged against it.</param>
public sealed record QueueItem(SimpleTrackDto Track, ArtworkDto? Artwork, bool Auto = false, Guid? Playlist = null)
{
    public Guid Id { get; } = Guid.NewGuid();
}

public enum PlaybackContextKind { Album, Playlist, Queue }

/// <summary>The album or playlist page the queue was started from; that page shows Pause on its accent pill.</summary>
public sealed record PlaybackContext(PlaybackContextKind Kind, Guid Id);

public enum RepeatMode { Off, All, One }

/// <summary>
/// The play queue and the audio engine behind it (ported from the iOS Player).
///
/// The engine's playlist only ever holds the playing track and the one after it, so gapless playback and
/// prefetching work while shuffle, repeat and queue edits stay here. <c>_loaded</c> mirrors that playlist:
/// _loaded[i] is the queue index of engine entry i. Everything runs on the UI thread; engine events arrive
/// through a channel that <see cref="Run"/> drains.
/// </summary>
public sealed partial class Player : ObservableObject
{
    public const int RecommendationsMax = 90;

    private readonly IAudioEngine _engine;
    private readonly Func<ICoralApi?> _api;
    private readonly List<QueueItem> _queue = [];
    private List<int> _loaded = [];
    private int _generation;
    private bool _idle = true;
    /// <summary>
    /// Set when Load swaps the track, cleared when the new file has loaded. Until then a position report is the
    /// old track's, arriving late, so it's ignored (finding 42): Previous must not take it as 3 s played.
    /// </summary>
    private bool _awaitingFile;
    private List<Guid> _unshuffled = [];
    private string? _seed;
    private readonly HashSet<Guid> _played = [];
    private CancellationTokenSource? _seeding;

    public Player(IAudioEngine engine, Func<ICoralApi?> api)
    {
        _engine = engine;
        _api = api;
    }

    /// <summary>The whole queue, autoplayed tracks included.</summary>
    public IReadOnlyList<QueueItem> Queue => _queue;

    /// <summary>Raised after any change to the queue or the playing index.</summary>
    public event EventHandler? QueueChanged;

    [ObservableProperty] private int? _index;
    [ObservableProperty] private PlaybackContext? _context;
    [ObservableProperty] private bool _paused = true;
    [ObservableProperty] private bool _buffering;
    [ObservableProperty] private double _position;
    [ObservableProperty] private double _duration;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _shuffle;
    [ObservableProperty] private RepeatMode _repeat = RepeatMode.Off;
    [ObservableProperty] private bool _autoplay = true;
    [ObservableProperty] private double _volume = 70;
    [ObservableProperty] private IReadOnlyList<SimpleTrackDto> _recommendations = [];
    [ObservableProperty] private int _recommendationsShown = 10;
    [ObservableProperty] private bool _recommendationsLoaded;

    public QueueItem? Current => Index is { } i && i >= 0 && i < _queue.Count ? _queue[i] : null;

    /// <summary>The user's tracks after the playing one (Up next), without autoplayed ones.</summary>
    /// <summary>Streaming quality (W5 Settings): null is Original, otherwise an AAC bitrate in kbps. Applies to tracks loaded next.</summary>
    public int? Bitrate { get; set; }

    public IEnumerable<QueueItem> UpNext => Index is { } i ? _queue.Skip(i + 1).Where(q => !q.Auto) : [];

    /// <summary>More like this as the lists show it: the first <see cref="RecommendationsShown"/>, never cutting off the one playing.</summary>
    public IReadOnlyList<SimpleTrackDto> ShownRecommendations
    {
        get
        {
            var n = RecommendationsShown;
            if (Current is { Auto: true } c)
            {
                var i = Recommendations.ToList().FindIndex(t => t.Id == c.Track.Id);
                if (i >= 0) n = Math.Max(n, i + 1);
            }
            return Recommendations.Take(n).ToList();
        }
    }

    public bool CanShowMore => Recommendations.Count > RecommendationsShown && RecommendationsShown < RecommendationsMax;

    /// <summary>Drains engine events on the calling (UI) thread until the engine shuts down.</summary>
    public async Task Run()
    {
        _engine.SetVolume(Volume);
        await foreach (var e in _engine.Events.ReadAllAsync())
            Handle(e);
    }

    // MARK: Controls

    /// <summary>W7: a downloaded track's file, played instead of streaming (null: stream it).</summary>
    public Func<Guid, string?>? LocalFile { get; set; }

    /// <summary>W7 offline: the server can't be reached, so only downloaded tracks play.</summary>
    public Func<bool>? IsOffline { get; set; }

    /// <summary>Offline, the tracks that can't play are left out (W7: they don't play); online, all of them.</summary>
    private IReadOnlyList<QueueItem> Playable(IReadOnlyList<QueueItem> items) =>
        IsOffline?.Invoke() == true ? items.Where(i => LocalFile?.Invoke(i.Track.Id) is not null).ToList() : items;

    public void Play(IReadOnlyList<QueueItem> items, int start = 0, PlaybackContext? context = null)
    {
        if (items.Count == 0) return;
        if (Playable(items) is var playable && playable.Count < items.Count)
        {
            // The chosen track may be missing: start at the next one that can play.
            var from = Math.Clamp(start, 0, items.Count - 1);
            var first = items.Skip(from).Concat(items.Take(from)).FirstOrDefault(playable.Contains);
            if (first is null) return;
            items = playable;
            start = playable.ToList().IndexOf(first);
        }
        start = Math.Clamp(start, 0, items.Count - 1);
        _queue.Clear();
        _unshuffled = [];
        if (Shuffle)
        {
            _unshuffled = items.Select(i => i.Id).ToList();
            _queue.Add(items[start]);
            _queue.AddRange(items.Where((_, i) => i != start).OrderBy(_ => Random.Shared.Next()));
        }
        else
        {
            _queue.AddRange(items);
        }
        Context = context;
        Load(Shuffle ? 0 : start);
        Reseed();
    }

    public void Play(IEnumerable<SimpleTrackDto> tracks, Func<SimpleTrackDto, ArtworkDto?> artwork, int start = 0,
        PlaybackContext? context = null, Guid? playlist = null) =>
        Play(tracks.Select(t => new QueueItem(t, artwork(t), Playlist: playlist)).ToList(), start, context);

    /// <summary>Plays the tracks in a random order (Shuffle pills): shuffle on, a random first track.</summary>
    public void ShufflePlay(IReadOnlyList<QueueItem> items, PlaybackContext? context = null)
    {
        if (items.Count == 0) return;
        _suppressReshuffle = true;
        Shuffle = true;
        _suppressReshuffle = false;
        Play(items, Random.Shared.Next(items.Count), context);
    }

    /// <summary>A tapped More like this track plays now as if autoplay had picked it; it never joins Up next.</summary>
    public void PlayRecommendation(SimpleTrackDto track, ArtworkDto? artwork)
    {
        var item = new QueueItem(track, artwork, Auto: true);
        if (Index is not { } i)
        {
            Play([item with { Auto = false }]);
            return;
        }
        DropPendingAuto();
        _queue.Insert(i + 1, item);
        Load(i + 1);
    }

    public void Jump(int queueIndex)
    {
        if (queueIndex >= 0 && queueIndex < _queue.Count) Load(queueIndex);
    }

    public void Enqueue(SimpleTrackDto track, ArtworkDto? artwork) => Enqueue([new QueueItem(track, artwork)]);

    public void PlayNext(SimpleTrackDto track, ArtworkDto? artwork) => PlayNext([new QueueItem(track, artwork)]);

    /// <summary>Add to queue: after everything queued. Nothing playing yet starts the first one. Returns the entries' ids (for Undo).</summary>
    public IReadOnlyList<Guid> Enqueue(IReadOnlyList<QueueItem> items)
    {
        items = Playable(items);
        if (items.Count == 0) return [];
        if (Current is null) { Play(items); return items.Select(i => i.Id).ToList(); }
        DropPendingAuto();
        var wasLast = Index is { } i && i == _queue.Count - 1;
        _queue.AddRange(items);
        var ids = items.Select(x => x.Track.Id).ToHashSet();
        Recommendations = Recommendations.Where(r => !ids.Contains(r.Id)).ToList();
        if (wasLast) RefreshNext();
        Changed();
        Reseed();
        return items.Select(x => x.Id).ToList();
    }

    /// <summary>Play next: right after the playing track, in order. Nothing playing yet starts the first one.</summary>
    public IReadOnlyList<Guid> PlayNext(IReadOnlyList<QueueItem> items)
    {
        items = Playable(items);
        if (items.Count == 0) return [];
        if (Current is null) { Play(items); return items.Select(i => i.Id).ToList(); }
        DropPendingAuto();
        if (Index is { } i) _queue.InsertRange(i + 1, items); else _queue.AddRange(items);
        var ids = items.Select(x => x.Track.Id).ToHashSet();
        Recommendations = Recommendations.Where(r => !ids.Contains(r.Id)).ToList();
        RefreshNext();
        Changed();
        Reseed();
        return items.Select(x => x.Id).ToList();
    }

    /// <summary>Undo for Play next / Add to queue: removes those entries, except the one playing.</summary>
    public void Remove(IReadOnlyCollection<Guid> ids)
    {
        var current = Current?.Id;
        if (!_queue.Any(q => ids.Contains(q.Id) && q.Id != current)) return;
        EditQueue(q => q.RemoveAll(x => ids.Contains(x.Id) && x.Id != current));
        Reseed();
    }

    /// <summary>Removes a queue entry by id. The playing track can't be removed.</summary>
    public void Remove(Guid id)
    {
        var i = _queue.FindIndex(q => q.Id == id);
        if (i < 0 || i == Index) return;
        EditQueue(q => q.RemoveAt(i));
        Reseed();
    }

    /// <summary>
    /// Moves within the user's queue as the Queue page lists it (autoplayed tracks left out): positions count
    /// queued tracks only, and autoplayed tracks keep their places.
    /// </summary>
    public void Move(int from, int to)
    {
        EditQueue(q =>
        {
            var slots = Enumerable.Range(0, q.Count).Where(i => !q[i].Auto).ToList();
            if (from < 0 || from >= slots.Count) return;
            to = Math.Clamp(to, 0, slots.Count - 1);
            var mine = slots.Select(s => q[s]).ToList();
            var item = mine[from];
            mine.RemoveAt(from);
            mine.Insert(to, item);
            for (var k = 0; k < slots.Count; k++) q[slots[k]] = mine[k];
        });
        Reseed();
    }

    /// <summary>Clear: keeps only the track that's playing. Autoplay lines up again after it.</summary>
    public void ClearQueue()
    {
        if (Current is not { } current) return;
        EditQueue(q =>
        {
            q.Clear();
            q.Add(current);
        });
        Reseed();
    }

    public void Toggle()
    {
        if (Current is null) return;
        if (_idle && Index is { } i)
        {
            Load(i);
            return;
        }
        _engine.SetPause(!Paused);
    }

    public void SetPaused(bool paused)
    {
        if (Current is null) return;
        if (!paused && _idle && Index is { } i)
        {
            Load(i);
            return;
        }
        _engine.SetPause(paused);
    }

    public void Next()
    {
        if (Index is { } i && NextIndex(i) is { } n) Load(n);
    }

    /// <summary>Restarts the track once it has really played 3 s since the change; otherwise goes back one.</summary>
    public void Previous()
    {
        if (Index is not { } i) return;
        if (!_awaitingFile && Position > 3) Seek(0);
        else if (i > 0) Load(i - 1);
        else if (Repeat == RepeatMode.All) Load(_queue.Count - 1);
        else Seek(0);
    }

    public void Seek(double seconds)
    {
        Position = seconds;
        _engine.Seek(seconds);
    }

    public void CycleRepeat() => Repeat = Repeat switch { RepeatMode.Off => RepeatMode.All, RepeatMode.All => RepeatMode.One, _ => RepeatMode.Off };

    public void ShowMoreRecommendations() => RecommendationsShown = Math.Min(RecommendationsShown + 10, RecommendationsMax);

    partial void OnVolumeChanged(double value) => _engine.SetVolume(value);

    partial void OnRepeatChanged(RepeatMode value)
    {
        _engine.SetLoopFile(value == RepeatMode.One);
        AutoChanged();
    }

    partial void OnAutoplayChanged(bool value) => AutoChanged();

    private bool _suppressReshuffle;

    partial void OnShuffleChanged(bool value)
    {
        if (_suppressReshuffle) return;
        if (value) ShuffleUpcoming(); else Unshuffle();
    }

    partial void OnRecommendationsChanged(IReadOnlyList<SimpleTrackDto> value) => RecommendationsListsChanged();

    partial void OnRecommendationsShownChanged(int value) => RecommendationsListsChanged();

    private void RecommendationsListsChanged()
    {
        OnPropertyChanged(nameof(ShownRecommendations));
        OnPropertyChanged(nameof(CanShowMore));
    }

    // MARK: Queue → engine

    private int? NextIndex(int i) => i + 1 < _queue.Count ? i + 1 : Repeat == RepeatMode.All && _queue.Count > 0 ? 0 : null;

    private void Load(int i)
    {
        var gen = ++_generation;
        Index = i;
        Position = 0;
        _awaitingFile = true;
        Duration = _queue[i].Track.DurationInSeconds;
        Error = null;
        Buffering = true;
        _loaded = [];
        var item = _queue[i];
        Changed();
        _ = Start();
        _played.Add(item.Track.Id);
        LineUpAuto();
        LogPlay(item);
        return;

        async Task Start()
        {
            var url = await StreamUrl(item.Track);
            if (url is null || gen != _generation) return;
            _engine.Replace(url);
            _engine.SetPause(false);
            // The engine reports pause only when it changes; after a failed track it may already be unpaused.
            Paused = false;
            _loaded = [i];
            AppendNext(gen);
        }
    }

    /// <summary>Queues the following track in the engine so it starts gaplessly.</summary>
    private void AppendNext(int gen)
    {
        if (Index is not { } i || NextIndex(i) is not { } n) return;
        var track = _queue[n].Track;
        _ = Append();
        return;

        async Task Append()
        {
            var url = await StreamUrl(track);
            if (url is null || gen != _generation || Index != i || _loaded is not [var only] || only != i) return;
            _engine.Append(url);
            _loaded.Add(n);
        }
    }

    /// <summary>Shuffle, repeat or the queue changed: replace whatever the engine was going to play next.</summary>
    private void RefreshNext()
    {
        if (Index is not { } i || _loaded.Count == 0) return;
        _generation++;
        _engine.ClearUpcoming();
        _loaded = [i];
        AppendNext(_generation);
    }

    private void EditQueue(Action<List<QueueItem>> edit)
    {
        var playing = Current?.Id;
        edit(_queue);
        var at = playing is { } id ? _queue.FindIndex(q => q.Id == id) : -1;
        Index = at >= 0 ? at : null;
        Changed();
        if (Index is not { } i || _loaded.Count == 0) return;
        _loaded = [i];
        RefreshNext();
    }

    private void ShuffleUpcoming()
    {
        _unshuffled = _queue.Where(q => !q.Auto).Select(q => q.Id).ToList();
        if (Index is not { } i) return;
        DropPendingAuto();
        EditQueue(q =>
        {
            var rest = q.Skip(i + 1).Where(x => !x.Auto).OrderBy(_ => Random.Shared.Next()).ToList();
            q.RemoveRange(i + 1, q.Count - i - 1);
            q.AddRange(rest);
        });
        Reseed();
    }

    private void Unshuffle()
    {
        if (_unshuffled.Count == 0)
        {
            RefreshNext();
            return;
        }
        var rank = _unshuffled.Select((id, n) => new IdRank(id, n)).ToDictionary(r => r.Id, r => r.Rank);
        DropPendingAuto();
        EditQueue(q =>
        {
            // Tracks added while shuffled keep their order, after the rest.
            var sorted = q.Where(x => !x.Auto).Select((x, n) => new ItemRank(x, rank.GetValueOrDefault(x.Id, int.MaxValue), n))
                .OrderBy(r => r.Rank).ThenBy(r => r.Offset).Select(r => r.Item).ToList();
            q.Clear();
            q.AddRange(sorted);
        });
        _unshuffled = [];
        Reseed();
    }

    private sealed record IdRank(Guid Id, int Rank);
    private sealed record ItemRank(QueueItem Item, int Rank, int Offset);

    private async Task<Uri?> StreamUrl(SimpleTrackDto track)
    {
        if (LocalFile?.Invoke(track.Id) is { } file) return new Uri(file);
        if (_api() is not { } api) return null;
        try
        {
            // Original: the stored file, which mpv plays as is (any codec). A bitrate: AAC over HLS, encoded as it plays
            // (the server only converts lossless sources), like the iOS app.
            var stream = Bitrate is { } br
                ? await api.Stream(track.Id, "hls:fmp4", $"aac:{br}")
                : await api.Stream(track.Id, "original", "original");
            return Rebase(api.Base, stream.Link);
        }
        catch (CoralApiException e)
        {
            Error = e.Unreachable ? "Can’t reach your Coral server. Retrying…" : e.Message;
            Buffering = false;
            Console.Error.WriteLine($"[Coral] no link for {track.Id} “{track.Title}”: {e.Message}");
            if (e.Unreachable)
            {
                var gen = _generation;
                await Task.Delay(TimeSpan.FromSeconds(5));
                if (gen == _generation && Error is not null && Index is { } i) Load(i);
            }
            return null;
        }
    }

    /// <summary>The server builds stream links from the host it was reached on; re-root them on the configured server.</summary>
    internal static Uri? Rebase(Uri server, string link)
    {
        if (!Uri.TryCreate(link, UriKind.RelativeOrAbsolute, out var u)) return null;
        var pathAndQuery = u.IsAbsoluteUri ? u.PathAndQuery : link;
        return new Uri(server, pathAndQuery.TrimStart('/'));
    }

    // MARK: Engine events

    internal void Handle(EngineEvent e)
    {
        switch (e)
        {
            case EngineEvent.Pause p:
                Paused = p.Paused;
                break;
            case EngineEvent.TimePos t:
                if (_awaitingFile) break;
                // Plenty for the seek bar, and keeps bindings quiet.
                if (Math.Abs(t.Seconds - Position) >= 0.25 || t.Seconds < Position) Position = t.Seconds;
                break;
            case EngineEvent.Duration d:
                if (d.Seconds > 0) Duration = d.Seconds;
                break;
            case EngineEvent.Buffering b:
                Buffering = b.IsBuffering;
                break;
            case EngineEvent.FileLoaded:
                Buffering = false;
                _awaitingFile = false;
                break;
            case EngineEvent.Idle idle:
                _idle = idle.IsIdle;
                if (idle.IsIdle && _loaded.Count <= 1 && Index is not null && !Buffering && Error is null)
                {
                    // Played past the end of the queue.
                    _engine.SetPause(true);
                    Paused = true;
                    Position = 0;
                }
                break;
            case EngineEvent.EndFile { Error: { } err }:
                Error = "Can’t play this track · skipping";
                Buffering = false;
                Console.Error.WriteLine($"[Coral] can't play {Current?.Track.Id}: {err}");
                var gen = ++_generation;
                _loaded = [];
                _engine.Stop();
                _engine.SetPause(true);
                Paused = true;
                Position = 0;
                _ = SkipLater();
                async Task SkipLater()
                {
                    await Task.Delay(TimeSpan.FromSeconds(2));
                    if (gen == _generation && Error is not null) Next();
                }
                break;
            case EngineEvent.PlaylistPos pos:
                // The engine moved on to the entry we appended: the next track started on its own.
                if (pos.Index <= 0 || pos.Index >= _loaded.Count) return;
                var n = _loaded[pos.Index];
                for (var k = 0; k < pos.Index; k++) _engine.RemoveEntry(0);
                _loaded = _loaded.Skip(pos.Index).ToList();
                Index = n;
                Position = 0;
                Duration = _queue[n].Track.DurationInSeconds;
                _played.Add(_queue[n].Track.Id);
                Changed();
                LineUpAuto();
                LogPlay(_queue[n]);
                AppendNext(_generation);
                break;
        }
    }

    // MARK: Autoplay

    private bool AutoOn => Autoplay && Repeat == RepeatMode.Off;

    /// <summary>More like this is about the whole queue: seeded from the last 10 tracks the user queued.</summary>
    private void Reseed()
    {
        var seen = new HashSet<Guid>();
        var seeds = _queue.Where(q => !q.Auto).Select(q => q.Track).Reverse().Where(t => seen.Add(t.Id)).Take(10).ToList();
        var key = string.Join(",", seeds.Select(s => s.Id));
        if (seeds.Count == 0 || key == _seed)
        {
            LineUpAuto();
            return;
        }
        _seed = key;
        RecommendationsShown = 10;
        _seeding?.Cancel();
        var cts = _seeding = new CancellationTokenSource();
        var queued = _queue.Where(q => !q.Auto).Select(q => q.Track.Id).ToHashSet();
        _ = Fetch();
        return;

        async Task Fetch()
        {
            if (_api() is not { } api) return;
            var lists = await Task.WhenAll(seeds.Select(async s =>
            {
                try { return Recommend.MoreLikeThis(await api.RecommendationsForTrack(s.Id, cts.Token), s); }
                catch (Exception e) when (e is CoralApiException or OperationCanceledException) { return []; }
            }));
            if (cts.IsCancellationRequested || _seed != key) return;
            var ranked = Recommend.Shared(lists).ToList();
            var ids = ranked.Select(t => t.Id).ToHashSet();
            ranked.AddRange(Recommend.Ranked(lists).Where(t => ids.Add(t.Id)));
            Recommendations = ranked
                .Where(t => !queued.Contains(t.Id) && (!_played.Contains(t.Id) || t.Id == Current?.Track.Id))
                .Take(RecommendationsMax).ToList();
            RecommendationsLoaded = true;
            LineUpAuto();
        }
    }

    /// <summary>On the last track, put the next recommendation after it so it plays (and preloads) like any other.</summary>
    private void LineUpAuto()
    {
        if (!AutoOn || Index is not { } i || i != _queue.Count - 1) return;
        var t = Recommendations.FirstOrDefault(r => !_played.Contains(r.Id) && r.Id != _queue[i].Track.Id);
        if (t is not null)
        {
            _queue.Add(new QueueItem(t, null, Auto: true));
            Changed();
            if (_loaded.Count > 0) RefreshNext();
            return;
        }
        if (!RecommendationsLoaded || _seed == _queue[i].Track.Id.ToString()) return;
        // Ran out: more like what's playing now.
        var now = _queue[i].Track;
        _seed = now.Id.ToString();
        _ = More();
        return;

        async Task More()
        {
            if (_api() is not { } api) return;
            try
            {
                var recs = await api.RecommendationsForTrack(now.Id);
                if (_seed != now.Id.ToString()) return;
                var fresh = Recommend.MoreLikeThis(recs, now).Where(r => !_played.Contains(r.Id) && Recommendations.All(x => x.Id != r.Id)).ToList();
                if (fresh.Count == 0) return;
                Recommendations = Recommendations.Concat(fresh).ToList();
                LineUpAuto();
            }
            catch (CoralApiException)
            {
            }
        }
    }

    private void AutoChanged()
    {
        if (AutoOn) LineUpAuto();
        else
        {
            DropPendingAuto();
            RefreshNext();
        }
    }

    /// <summary>Removes autoplayed tracks that haven't played yet.</summary>
    private void DropPendingAuto()
    {
        if (Index is not { } i) return;
        var before = _queue.Count;
        for (var k = _queue.Count - 1; k > i; k--)
            if (_queue[k].Auto) _queue.RemoveAt(k);
        if (_queue.Count != before)
        {
            _loaded = _loaded.Where(x => x < _queue.Count).ToList();
            Changed();
        }
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(UpNext));
        OnPropertyChanged(nameof(ShownRecommendations));
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void LogPlay(QueueItem item)
    {
        if (_api() is not { } api) return;
        _ = Log();
        return;

        async Task Log()
        {
            try { await api.LogPlay(item.Track.Id, item.Playlist); }
            catch (CoralApiException e) { Console.Error.WriteLine($"[Coral] couldn't log a play: {e.Message}"); }
        }
    }
}
