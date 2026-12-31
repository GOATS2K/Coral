using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.Playback;

/// <summary>One entry in the play queue.</summary>
/// <param name="Auto">Played by autoplay from More like this, not queued by the user: the queue lists leave it out.</param>
/// <param name="Playlist">The user playlist it was played from: plays are logged against it.</param>
/// <param name="Seed">A More like this click, an autoplay item or a radio's track: the track it was recommended from.</param>
/// <param name="SeedPlaylist">
/// A playlist suggestion: the playlist it was suggested for. It stays on this computer (the hub's queue item has no
/// field for it).
/// </param>
public sealed record QueueItem(SimpleTrackDto Track, ArtworkDto? Artwork, bool Auto = false, Guid? Playlist = null, Guid? Seed = null,
    Guid? SeedPlaylist = null)
{
    /// <summary>The entry's id (the hub's itemId): new for every entry, or the one another device gave it.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// The entry of <see cref="Playlist"/> it was played from: tells two copies of a track apart when the playlist is
    /// reordered. It stays on this computer (the hub's queue item has no field for it).
    /// </summary>
    public Guid? PlaylistEntry { get; init; }

    public static QueueItem Of(PlaylistTrackDto entry, Guid playlist) => new(entry.Track, null, Playlist: playlist) { PlaylistEntry = entry.Id };
}

/// <summary>The order of the queue's entries at one moment, without lined-up autoplay (<see cref="Player.PutBack"/>).</summary>
/// <param name="Unshuffled">The order for "shuffle off"; null with shuffle off.</param>
public sealed record QueueOrder(IReadOnlyList<Guid> Items, IReadOnlyList<Guid>? Unshuffled);

/// <summary>A whole player state, to show another device's playback or to carry on with it here.</summary>
/// <param name="Position">Seconds into the current entry.</param>
/// <param name="Volume">0...100; null keeps this computer's volume.</param>
public sealed record PlayerState(
    IReadOnlyList<QueueItem> Queue, int? Index, bool Playing, double Position, bool Shuffle, IReadOnlyList<Guid>? Unshuffled,
    RepeatMode Repeat, bool Autoplay, double? Volume, PlaybackContext? Context);

/// <remarks>Other: a named source with no page, such as a playlist's More like this (iOS sends Other with the name).</remarks>
public enum PlaybackContextKind { Album, Playlist, Queue, Artist, Favourites, Tracks, Search, Other, Radio }

/// <summary>
/// Where the queue was started from. An album or playlist page shows Pause on its accent pill while it plays; the
/// player bar's title opens it.
/// </summary>
/// <param name="Name">Artist: the artist's name. Search: the query. Unused (null) for the rest.</param>
public sealed record PlaybackContext(PlaybackContextKind Kind, Guid Id, string? Name = null);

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
    /// old track's, arriving late, so it's ignored: Previous must not take it as 3 s played.
    /// </summary>
    private bool _awaitingFile;
    /// <summary>What the engine plays now, and the entry after it.</summary>
    private Source? _source, _nextSource;
    /// <summary>With <see cref="Source.Parts"/>: how many seconds of the stream mpv has read (its length, until the playlist is complete).</summary>
    private double _has;
    private List<Guid> _unshuffled = [];
    private string? _seed;
    private readonly HashSet<Guid> _played = [];
    private CancellationTokenSource? _seeding;

    private readonly TimeProvider _time;

    /// <summary>The clock the player waits on; tests pass a fake one.</summary>
    public TimeProvider Time => _time;

    /// <summary>The play heard here: logged with its id, and its listened seconds reported.</summary>
    private readonly PlayReporter _plays;

    public Player(IAudioEngine engine, Func<ICoralApi?> api, TimeProvider? time = null)
    {
        _engine = engine;
        _api = api;
        _time = time ?? TimeProvider.System;
        _plays = new PlayReporter(api);
    }

    /// <summary>The play being reported (null: none), for tests.</summary>
    internal Guid? PlayId => _plays.PlayId;

    /// <summary>
    /// Ends the play heard here and reports it (sign-out, before the session ends). The task never fails.
    /// </summary>
    public Task EndPlay() => _plays.End();

    /// <summary>Quitting: reports the play heard here, waiting at most <paramref name="wait"/>.</summary>
    public void EndPlayNow(TimeSpan wait) => _plays.EndNow(wait);

    /// <summary>The whole queue, autoplayed tracks included.</summary>
    public IReadOnlyList<QueueItem> Queue => _queue;

    /// <summary>Raised after any change to the queue or the playing index.</summary>
    public event EventHandler? QueueChanged;

    /// <summary>Raised when the user seeks (not as the track plays on).</summary>
    public event EventHandler? Seeked;

    /// <summary>
    /// Play on: another device is playing. The controls send it commands instead of playing here, and
    /// <see cref="Mirror"/> shows its state. Null: this computer plays.
    /// </summary>
    public Action<Coral.Desktop.Api.PlaybackCommandDto>? Remote { get; set; }

    /// <summary>The volume mpv plays at; differs from <see cref="Volume"/> after mirroring another device.</summary>
    private double _engineVolume = double.NaN;

    private void ApplyVolume(double value)
    {
        _engineVolume = value;
        _engine.SetVolume(value);
        VolumeSet?.Invoke(value);
    }

    /// <summary>
    /// Playback starts here (a load, or unpausing): if the volume shown came from another device (Play here, a transfer
    /// to this computer), mpv plays at it and it's saved. Only then: a disconnect or a device going offline isn't playing
    /// here yet.
    /// </summary>
    private void PlayingHere()
    {
        if (_engineVolume != Volume) ApplyVolume(Volume);
    }

    /// <summary>
    /// Play on: a change on this slider holds it until <see cref="VolumeHold"/> after the last change. Reports in that
    /// time don't move it (they may be from before the command landed). Then it shows the latest reported volume.
    /// </summary>
    public static readonly TimeSpan VolumeHold = TimeSpan.FromSeconds(1);
    /// <summary>Bumped by each change and when the hold ends: only the last change's wait ends the hold.</summary>
    private int _volumeHoldVersion;
    private bool _volumeHeld;
    /// <summary>The volume the playing device last reported, shown when the hold ends.</summary>
    private double? _reportedVolume;

    private async Task HoldVolume()
    {
        var version = ++_volumeHoldVersion;
        _volumeHeld = true;
        await Task.Delay(VolumeHold, _time);
        if (version != _volumeHoldVersion) return;
        EndVolumeHold();
        if (Remote is not null && _reportedVolume is { } v) ShowVolume(v);
    }

    private void EndVolumeHold()
    {
        _volumeHoldVersion++;
        _volumeHeld = false;
        _volumeSendVersion++;
        _volumeSendWaiting = false;
    }

    /// <summary>
    /// Play on: a dragged slider changes the volume at every move. The playing device gets at most one SetVolume per
    /// <see cref="VolumeSendGap"/>, and always the last value.
    /// </summary>
    public static readonly TimeSpan VolumeSendGap = TimeSpan.FromMilliseconds(150);
    private long? _volumeSentAt;
    /// <summary>A send is waiting for the gap to pass; it sends the volume of that moment.</summary>
    private bool _volumeSendWaiting;
    /// <summary>Bumped when the hold ends early (leaving Play on): a waiting send is dropped.</summary>
    private int _volumeSendVersion;

    private void SendVolume()
    {
        if (_volumeSendWaiting) return;
        var wait = _volumeSentAt is { } at ? VolumeSendGap - _time.GetElapsedTime(at) : TimeSpan.Zero;
        if (wait <= TimeSpan.Zero) SendVolumeNow();
        else SendVolumeAfter(wait).Forget();
    }

    private async Task SendVolumeAfter(TimeSpan wait)
    {
        var version = _volumeSendVersion;
        _volumeSendWaiting = true;
        await Task.Delay(wait, _time);
        if (version != _volumeSendVersion) return;
        _volumeSendWaiting = false;
        SendVolumeNow();
    }

    private void SendVolumeNow()
    {
        _volumeSentAt = _time.GetTimestamp();
        Send(new(Coral.Desktop.Api.PlaybackCommandKind.SetVolume, Volume: Math.Clamp(Volume / 100, 0, 1)));
    }

    /// <summary>Shows a volume on the slider without sending or playing it.</summary>
    private void ShowVolume(double value)
    {
        Mirroring = true;
        try { Volume = value; }
        finally { Mirroring = false; }
    }

    /// <summary>True while <see cref="Mirror"/> applies another device's state (no commands, no reports).</summary>
    public bool Mirroring { get; private set; }

    /// <summary>The queue's item ids before shuffling, while shuffled.</summary>
    public IReadOnlyList<Guid>? UnshuffledOrder => Shuffle && _unshuffled.Count > 0 ? _unshuffled : null;

    /// <summary>False when the audio engine didn't load: nothing can start playing on this computer.</summary>
    public bool CanPlayHere
    {
        get => _canPlayHere ?? _engine is not NoAudioEngine;
        internal set => SetProperty(ref _canPlayHere, value); // snapshots: the can't-play frames with a working engine
    }
    private bool? _canPlayHere;

    /// <summary>Why the audio engine didn't load, when it didn't.</summary>
    public AudioEngineFailure? EngineFailure => (_engine as NoAudioEngine)?.Failure;

    /// <summary>Called instead of playing here when <see cref="CanPlayHere"/> is false (the banner).</summary>
    public Action? CantPlayHere { get; set; }

    /// <summary>
    /// What the user last tried to play here, as hub commands, so picking a device from the banner's menu plays
    /// it there. Null: resume the queue as it is.
    /// </summary>
    public IReadOnlyList<Coral.Desktop.Api.PlaybackCommandDto>? Attempted { get; private set; }

    /// <summary>True (and the banner shown) when this would start playing here but this computer can't play.</summary>
    private bool Blocked(params Coral.Desktop.Api.PlaybackCommandDto[] request)
    {
        if (CanPlayHere || Remote is not null) return false;
        Attempted = request.Length > 0 ? request : null;
        CantPlayHere?.Invoke();
        return true;
    }

    private static Coral.Desktop.Api.PlaybackCommandDto PlayTracks(IReadOnlyList<QueueItem> items, int start, PlaybackContext? context) =>
        new(Coral.Desktop.Api.PlaybackCommandKind.PlayTracks, TrackIds: items.Select(i => i.Track.Id).ToList(),
            StartIndex: Math.Clamp(start, 0, Math.Max(0, items.Count - 1)), Context: Hub(context));

    /// <summary>False while the music is to carry on at another device, once the server is back.</summary>
    public Func<bool> RetriesHere { get; set; } = () => true;

    /// <summary>
    /// The queue from where it is, as commands for a device that takes over with nothing. Shuffle goes off first, or it
    /// would mix the rest again; the recommendations after the queue find themselves there.
    /// </summary>
    internal IReadOnlyList<Coral.Desktop.Api.PlaybackCommandDto> CarryOn()
    {
        var items = _queue.Where((q, i) => !q.Auto || i <= Index).ToList();
        return
        [
            new(Coral.Desktop.Api.PlaybackCommandKind.SetShuffle, On: false),
            PlayTracks(items, Index ?? 0, Context),
            new(Coral.Desktop.Api.PlaybackCommandKind.Seek, PositionMs: (int)(Position * 1000)),
        ];
    }

    private bool Send(Coral.Desktop.Api.PlaybackCommandDto command)
    {
        if (Remote is not { } remote) return false;
        remote(command);
        return true;
    }

    private static Coral.Desktop.Api.PlaybackCommandDto Command(Coral.Desktop.Api.PlaybackCommandKind kind) => new(kind);

    [ObservableProperty] private int? _index;
    [ObservableProperty] private PlaybackContext? _context;
    [ObservableProperty] private bool _paused = true;

    /// <summary>Audio is (about to be) heard: a track is loaded and not paused.</summary>
    public bool Playing => Current is not null && !Paused;
    [ObservableProperty] private bool _buffering;

    /// <summary>
    /// Play on: a track was loaded or a seek made, and the playhead hasn't moved yet (libmpv is still opening or
    /// buffering the stream, 0.3–1 s). Reports say paused until it moves, so other devices don't run ahead.
    /// </summary>
    [ObservableProperty] private bool _starting;
    private double _startingFrom;

    private void StartAudio(double from)
    {
        _startingFrom = from;
        Starting = true;
    }
    [ObservableProperty] private double _position;
    [ObservableProperty] private double _duration;
    /// <summary>The loaded part that holds the position, in seconds of the track; null shows none.</summary>
    [ObservableProperty] private LoadedRange? _loadedPart;
    /// <summary>What the engine has loaded of the file it plays; null until it says so.</summary>
    private EngineEvent.Cached? _cached;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private bool _shuffle;
    [ObservableProperty] private RepeatMode _repeat = RepeatMode.Off;
    [ObservableProperty] private bool _autoplay = true;
    /// <summary>0...100: full on a first start (the user: it never started at 100%); then the saved volume.</summary>
    [ObservableProperty] private double _volume = 100;

    /// <summary>The volume was set here, on this computer's playback (not mirrored from another device): save it.</summary>
    public Action<double>? VolumeSet { get; set; }
    [ObservableProperty] private IReadOnlyList<SimpleTrackDto> _recommendations = [];
    [ObservableProperty] private int _recommendationsShown = 10;
    [ObservableProperty] private bool _recommendationsLoaded;

    public QueueItem? Current => Index is { } i && i >= 0 && i < _queue.Count ? _queue[i] : null;

    /// <summary>The user's tracks after the playing one (Up next), without autoplayed ones.</summary>
    /// <summary>Streaming quality (Settings): null is Original, otherwise an AAC bitrate in kbps. Applies to tracks loaded next.</summary>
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

    /// <summary>
    /// The seed each More like this track came from: of the queued tracks the list was built from, the one whose own
    /// list ranks it best (a tie goes to the newest queued track). Swapped whole, on the UI thread.
    /// </summary>
    private IReadOnlyDictionary<Guid, Guid> _seedOf = new Dictionary<Guid, Guid>();

    /// <summary>The track a More like this track was recommended from, or null.</summary>
    public Guid? SeedFor(Guid trackId) => _seedOf.TryGetValue(trackId, out var seed) ? seed : null;

    private Guid? Seeded(Guid trackId) =>
        (SeedFor(trackId) ?? Current?.Track.Id) is { } seed && seed != trackId ? seed : null;

    public bool CanShowMore => Recommendations.Count > RecommendationsShown && RecommendationsShown < RecommendationsMax;

    /// <summary>Drains engine events on the calling (UI) thread until the engine shuts down.</summary>
    public async Task Run()
    {
        _engineVolume = Volume;
        _engine.SetVolume(Volume);
        await foreach (var e in _engine.Events.ReadAllAsync())
        {
            try
            {
                Handle(e);
            }
            catch (Exception x)
            {
                // The loop goes on: without it the next track never starts.
                ErrorNet.Catch($"the engine's {e.GetType().Name}", x);
            }
        }
    }

    // MARK: Controls

    /// <summary>A downloaded track's file, played instead of streaming (null: stream it).</summary>
    public Func<Guid, string?>? LocalFile { get; set; }

    /// <summary>The same, asked again: a file can move to another folder before the engine opens it.</summary>
    public Func<Guid, Task<string?>>? FindFile { get; set; }
    /// <summary>The downloaded files the engine was given, by track.</summary>
    private readonly Dictionary<Guid, string> _given = [];
    /// <summary>The engine is done with the current track, and says so before it says that the next one is on.</summary>
    private bool _ended;

    /// <summary>The library on this computer, while it is the one in use: a track's own file, or its server's address.</summary>
    public Services.ThisComputer? ThisComputer { get; set; }

    /// <summary>Offline: the server can't be reached, so only downloaded tracks play.</summary>
    public Func<bool>? IsOffline { get; set; }

    /// <summary>Offline, the tracks that can't play are left out (they don't play); online, all of them.</summary>
    private IReadOnlyList<QueueItem> Playable(IReadOnlyList<QueueItem> items) =>
        IsOffline?.Invoke() == true ? items.Where(i => LocalFile?.Invoke(i.Track.Id) is not null).ToList() : items;

    /// <param name="at">Where the first track starts, in seconds (a tune of a mix).</param>
    public void Play(IReadOnlyList<QueueItem> items, int start = 0, PlaybackContext? context = null, double at = 0)
    {
        if (items.Count == 0) return;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.PlayTracks, TrackIds: items.Select(i => i.Track.Id).ToList(),
                StartIndex: Math.Clamp(start, 0, items.Count - 1), Context: Hub(context))))
        {
            if (at > 0) Send(new(Coral.Desktop.Api.PlaybackCommandKind.Seek, PositionMs: (int)(at * 1000)));
            return;
        }
        Coral.Desktop.Api.PlaybackCommandDto[] request = [new(Coral.Desktop.Api.PlaybackCommandKind.SetShuffle, On: Shuffle), PlayTracks(items, start, context)];
        if (Blocked(at > 0 ? [..request, new(Coral.Desktop.Api.PlaybackCommandKind.Seek, PositionMs: (int)(at * 1000))] : request)) return;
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
        var begin = Shuffle ? 0 : start;
        Load(begin, at);
        // From a tune of a mix it is a play of the mix like any other
        if (at > 0) _plays.Start(_queue[begin]);
        Reseed();
    }

    public void Play(IEnumerable<SimpleTrackDto> tracks, Func<SimpleTrackDto, ArtworkDto?> artwork, int start = 0,
        PlaybackContext? context = null) =>
        Play(tracks.Select(t => new QueueItem(t, artwork(t))).ToList(), start, context);

    /// <summary>Plays the tracks in a random order (Shuffle pills): shuffle on, a random first track.</summary>
    public void ShufflePlay(IReadOnlyList<QueueItem> items, PlaybackContext? context = null)
    {
        if (items.Count == 0) return;
        if (Remote is not null)
        {
            Send(new(Coral.Desktop.Api.PlaybackCommandKind.SetShuffle, On: true));
            Play(items, Random.Shared.Next(items.Count), context);
            return;
        }
        if (Blocked(new(Coral.Desktop.Api.PlaybackCommandKind.SetShuffle, On: true), PlayTracks(items, Random.Shared.Next(items.Count), context))) return;
        _suppressReshuffle = true;
        Shuffle = true;
        _suppressReshuffle = false;
        Play(items, Random.Shared.Next(items.Count), context);
    }

    /// <summary>A tapped More like this track plays now as if autoplay had picked it; it never joins Up next.</summary>
    public void PlayRecommendation(SimpleTrackDto track, ArtworkDto? artwork)
    {
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.PlayInterlude, TrackIds: [track.Id]))) return;
        if (Blocked(PlayTracks([new QueueItem(track, artwork)], 0, null))) return;
        var item = new QueueItem(track, artwork, Auto: true, Seed: Seeded(track.Id));
        if (Index is not { } i)
        {
            Play([item with { Auto = false }]);
            return;
        }
        DropPendingAuto();
        _queue.Insert(i + 1, item);
        Load(i + 1);
    }

    /// <summary>
    /// A track hidden from recommendations leaves More like this, and its autoplay items that haven't played yet leave
    /// the queue (through <see cref="Remove(IReadOnlyCollection{Guid})"/>, so a device this computer controls is told too).
    /// The playing track keeps playing.
    /// </summary>
    public void DropRecommendation(Guid trackId)
    {
        if (Recommendations.Any(r => r.Id == trackId)) Recommendations = Recommendations.Where(r => r.Id != trackId).ToList();
        if (Index is not { } i) return;
        var ids = _queue.Skip(i + 1).Where(q => q.Auto && q.Track.Id == trackId).Select(q => q.Id).ToList();
        if (ids.Count > 0) Remove(ids);
    }

    public void Jump(int queueIndex)
    {
        if (queueIndex < 0 || queueIndex >= _queue.Count) return;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.JumpTo, ItemId: _queue[queueIndex].Id))) return;
        Load(queueIndex);
    }

    public void Enqueue(SimpleTrackDto track, ArtworkDto? artwork) => Enqueue([new QueueItem(track, artwork)]);

    public void PlayNext(SimpleTrackDto track, ArtworkDto? artwork) => PlayNext([new QueueItem(track, artwork)]);

    /// <summary>Add to queue: after everything queued. Nothing playing yet starts the first one. Returns the entries' ids (for Undo).</summary>
    public IReadOnlyList<Guid> Enqueue(IReadOnlyList<QueueItem> items)
    {
        // Another device can ask for a track the server no longer has.
        if (items.Count == 0) return [];
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.AddToQueue, TrackIds: items.Select(i => i.Track.Id).ToList()))) return [];
        if (Blocked(PlayTracks(items, 0, null))) return [];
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

    /// <summary>
    /// The rest of a long list joins the queue that has started: before and after it, or among the tracks to come with
    /// shuffle on. The playing track goes on.
    /// </summary>
    public void FillAround(IReadOnlyList<SimpleTrackDto> before, IReadOnlyList<SimpleTrackDto> after)
    {
        if (Remote is not null || Index is not { } i) return;
        var first = Playable(before.Select(t => new QueueItem(t, null)).ToList());
        var last = Playable(after.Select(t => new QueueItem(t, null)).ToList());
        if (first.Count + last.Count == 0) return;
        DropPendingAuto();
        if (Shuffle)
        {
            _unshuffled = [.. first.Select(q => q.Id), .. _unshuffled, .. last.Select(q => q.Id)];
            EditQueue(q =>
            {
                var rest = q.Skip(i + 1).Concat(first).Concat(last).OrderBy(_ => Random.Shared.Next()).ToList();
                q.RemoveRange(i + 1, q.Count - i - 1);
                q.AddRange(rest);
            });
        }
        else if (first.Count == 0 && i < _queue.Count - 1)
        {
            // The next track stays the next: the audio engine has it already.
            _queue.AddRange(last);
            Changed();
        }
        else
        {
            EditQueue(q =>
            {
                q.InsertRange(0, first);
                q.AddRange(last);
            });
        }
        Reseed();
    }

    /// <summary>Play next: right after the playing track, in order. Nothing playing yet starts the first one.</summary>
    public IReadOnlyList<Guid> PlayNext(IReadOnlyList<QueueItem> items)
    {
        if (items.Count == 0) return [];
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.PlayNext, TrackIds: items.Select(i => i.Track.Id).ToList()))) return [];
        if (Blocked(PlayTracks(items, 0, null))) return [];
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
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.Remove, ItemIds: ids.Where(id => id != current).ToList()))) return;
        EditQueue(q => q.RemoveAll(x => ids.Contains(x.Id) && x.Id != current));
        Reseed();
    }

    /// <summary>Removes a queue entry by id. The playing track can't be removed.</summary>
    public void Remove(Guid id)
    {
        var i = _queue.FindIndex(q => q.Id == id);
        if (i < 0 || i == Index) return;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.Remove, ItemIds: [id]))) return;
        EditQueue(q => q.RemoveAt(i));
        Reseed();
    }

    /// <summary>
    /// Moves within the user's queue as the Queue page lists it (autoplayed tracks left out): positions count
    /// queued tracks only, and autoplayed tracks keep their places.
    /// </summary>
    public void Move(int from, int to)
    {
        if (Remote is not null)
        {
            var mine = _queue.Where(q => !q.Auto).ToList();
            if (from < 0 || from >= mine.Count) return;
            to = Math.Clamp(to, 0, mine.Count - 1);
            var item = mine[from];
            mine.RemoveAt(from);
            Send(new(Coral.Desktop.Api.PlaybackCommandKind.Move, ItemId: item.Id, AfterItemId: to == 0 ? null : mine[to - 1].Id));
            return;
        }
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

    /// <summary>
    /// The playlist was reordered: its tracks in this queue take the new order (<see cref="PlaylistOrder.Arrange"/>), and
    /// the playing track plays on. With shuffle on only the order for "shuffle off" changes. Another device's queue stays.
    /// </summary>
    /// <param name="before">The playlist's entries before the move.</param>
    /// <param name="after">The same entries in their new order.</param>
    /// <returns>The queue's order until now, for <see cref="PutBack"/>; null when nothing here is from this playlist.</returns>
    public QueueOrder? FollowPlaylist(Guid playlist, IReadOnlyList<PlaylistTrackDto> before, IReadOnlyList<PlaylistTrackDto> after)
    {
        if (Remote is not null || _queue.All(q => q.Playlist != playlist)) return null;
        var order = Order();
        var items = PlaylistOrder.Match(UnshuffledOrder is null ? WithoutPendingAuto() : ItemsOf(_unshuffled), playlist, before);
        // The entries just matched stay known for the next move
        var matched = items.ToDictionary(q => q.Id);
        for (var i = 0; i < _queue.Count; i++) _queue[i] = matched.GetValueOrDefault(_queue[i].Id, _queue[i]);
        Take(PlaylistOrder.Arrange(items, Current?.Id, playlist, after));
        return order;
    }

    /// <summary>
    /// The exact order from before a move that wasn't saved. False, with nothing changed, when the queue has other
    /// entries by now or shuffle was switched.
    /// </summary>
    public bool PutBack(QueueOrder order)
    {
        var now = Order();
        if (Remote is not null || now.Unshuffled is null != order.Unshuffled is null || !now.Items.ToHashSet().SetEquals(order.Items)) return false;
        Take(ItemsOf(order.Unshuffled ?? order.Items));
        return true;
    }

    private QueueOrder Order() => new(WithoutPendingAuto().Select(q => q.Id).ToList(), UnshuffledOrder?.ToList());

    /// <summary>The queue without the autoplay track lined up after the playing one.</summary>
    private List<QueueItem> WithoutPendingAuto() => _queue.Where((q, k) => !q.Auto || k <= Index).ToList();

    /// <summary>These entries, without those that left the queue. From another device an id can be in the list twice.</summary>
    private List<QueueItem> ItemsOf(IReadOnlyList<Guid> ids)
    {
        var items = _queue.ToDictionary(q => q.Id);
        return ids.Distinct().Where(items.ContainsKey).Select(id => items[id]).ToList();
    }

    /// <summary>The queue's entries in this order; with shuffle on, the order for "shuffle off".</summary>
    private void Take(List<QueueItem> items)
    {
        var ids = items.Select(q => q.Id).ToList();
        if (UnshuffledOrder is { } unshuffled)
        {
            if (ids.SequenceEqual(unshuffled)) return;
            _unshuffled = ids;
            Changed(); // other devices get the new order
            return;
        }
        if (ids.SequenceEqual(Order().Items)) return;
        EditQueue(q =>
        {
            q.Clear();
            q.AddRange(items);
        });
        Reseed();
    }

    /// <summary>Clear: keeps only the track that's playing. Autoplay lines up again after it.</summary>
    public void ClearQueue()
    {
        if (Current is not { } current) return;
        if (Remote is not null)
        {
            var rest = _queue.Where(q => q.Id != current.Id).Select(q => q.Id).ToList();
            if (rest.Count > 0) Send(new(Coral.Desktop.Api.PlaybackCommandKind.Remove, ItemIds: rest));
            return;
        }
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
        if (Send(Command(Paused ? Coral.Desktop.Api.PlaybackCommandKind.Play : Coral.Desktop.Api.PlaybackCommandKind.Pause))) return;
        // Play on a computer that can't play says so, as playing anything else does.
        // A blocked resume remembers it: the device picked from the banner plays this queue.
        if (Paused && Blocked(Command(Coral.Desktop.Api.PlaybackCommandKind.Play))) return;
        PauseHere(!Paused);
    }

    public void SetPaused(bool paused)
    {
        if (Current is null) return;
        if (Send(Command(paused ? Coral.Desktop.Api.PlaybackCommandKind.Pause : Coral.Desktop.Api.PlaybackCommandKind.Play))) return;
        if (!paused && Blocked(Command(Coral.Desktop.Api.PlaybackCommandKind.Play))) return;
        PauseHere(paused);
    }

    private void PauseHere(bool paused)
    {
        // A load waits: the track starts, or stays paused, when it is ready (Handle, FileLoaded)
        if (_awaitingFile && Error is null && (_pendingStart is not null || _loaded.Count == 0))
        {
            _pendingStart = (_pendingStart ?? new PendingStart(Position, Play: true)) with { Play = !paused };
            Paused = paused;
            if (paused) _engine.SetPause(true);
            return;
        }
        if (!paused && _idle && Index is { } i)
        {
            Load(i, Position, samePlay: FailedInSamePlay);
            return;
        }
        if (!paused) PlayingHere();
        _engine.SetPause(paused);
    }

    // MARK: A mix's tunes

    private MixDto? _mix;

    /// <summary>The playing track's tracklist, when it is a mix. The shell sets it once when the mix starts.</summary>
    public MixDto? Mix
    {
        get => _mix;
        set
        {
            if (SetProperty(ref _mix, value)) OnPropertyChanged(nameof(HasNext));
        }
    }

    /// <summary>The playing mix with its lines; null for any other track, and until the mix has lines.</summary>
    public MixDto? ShownMix => Mix is { Tunes.Count: > 0 } mix && mix.Track.Id == Current?.Track.Id ? mix : null;

    /// <summary>The tune of the moment, while a mix plays.</summary>
    public MixTuneDto? TuneNow => ShownMix is { } mix ? mix.TuneAt(Position + 0.5) : null;

    /// <summary>
    /// Skipping in a mix goes from tune to tune. Next: the next tune's start. Previous: this tune's start, or the one
    /// before in its first 3 seconds. Null outside a mix, in one that can't play, and past its first or last tune: then
    /// the queue moves.
    /// </summary>
    private int? TuneStart(int step)
    {
        if (Error is not null || ShownMix is not { } mix) return null;
        var starts = mix.Starts();
        if (step > 0) return starts.Cast<int?>().FirstOrDefault(s => s > Position + 0.5);
        var now = starts.FindLastIndex(s => s <= Position);
        if (now >= 0 && Position - starts[now] >= 3) return starts[now];
        return now > 0 ? starts[now - 1] : null;
    }

    public void Next()
    {
        if (TuneStart(1) is { } at) Seek(at);
        else NextTrack();
    }

    private void NextTrack()
    {
        if (Send(Command(Coral.Desktop.Api.PlaybackCommandKind.Next))) return;
        if (Index is { } i && NextIndex(i) is { } n) Load(n);
    }

    /// <summary>Restarts the track once it has really played 3 s since the change; otherwise goes back one.</summary>
    public void Previous()
    {
        if (Index is not { } i) return;
        if (TuneStart(-1) is { } at)
        {
            Seek(at);
            return;
        }
        if (Send(Command(Coral.Desktop.Api.PlaybackCommandKind.Previous))) return;
        if (!_awaitingFile && Position > 3) Seek(0);
        else if (i > 0) Load(i - 1);
        else if (Repeat == RepeatMode.All) Load(_queue.Count - 1);
        else Seek(0);
    }

    public void Seek(double seconds)
    {
        Position = seconds;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.Seek, PositionMs: (int)(seconds * 1000)))) return;
        if (Index is { } i && _loaded.Count > 0 && (_awaitingFile || !_idle) && OutsideTheStream(seconds))
        {
            _plays.Jumped();
            Load(i, seconds, _pendingStart?.Play ?? !Paused, samePlay: true);
            Seeked?.Invoke(this, EventArgs.Empty);
            return;
        }
        // The file hasn't loaded yet (Play on sends PlayTracks and Seek at once): it starts there when it has
        if (_awaitingFile)
        {
            _pendingStart = (_pendingStart ?? new PendingStart(seconds, Play: true)) with { At = seconds };
            if (Error is null) Paused = !_pendingStart.Play;
        }
        // Until the engine has the new file, a seek would move the one before
        if (!_awaitingFile || _loaded.Count > 0) _engine.Seek(seconds - StreamStart);
        ShowLoaded();
        _plays.Jumped();
        StartAudio(seconds);
        Seeked?.Invoke(this, EventArgs.Empty);
    }

    public void CycleRepeat() => Repeat = Repeat switch { RepeatMode.Off => RepeatMode.All, RepeatMode.All => RepeatMode.One, _ => RepeatMode.Off };

    public void ShowMoreRecommendations() => RecommendationsShown = Math.Min(RecommendationsShown + 10, RecommendationsMax);

    partial void OnVolumeChanged(double value)
    {
        // Mirroring another device shows its volume; it reaches mpv once playback starts here (PlayingHere).
        if (Mirroring) return;
        if (Remote is not null)
        {
            SendVolume();
            HoldVolume().Forget();
            return;
        }
        ApplyVolume(value);
    }

    partial void OnRepeatChanged(RepeatMode value)
    {
        if (Mirroring) return;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.SetRepeat, Repeat: Hub(value)))) return;
        LoopFile();
        AutoChanged();
        // The next track was kept out of the engine (AppendNext)
        if (StreamStart > 0 && _loaded.Count == 1) RefreshNext();
    }

    partial void OnAutoplayChanged(bool value)
    {
        if (Mirroring) return;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.SetAutoplay, On: value))) return;
        AutoChanged();
    }

    private bool _suppressReshuffle;

    partial void OnShuffleChanged(bool value)
    {
        if (_suppressReshuffle || Mirroring) return;
        if (Send(new(Coral.Desktop.Api.PlaybackCommandKind.SetShuffle, On: value))) return;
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

    /// <summary>Whether Next has a tune or a track to go to (the end of the queue, unless repeating all).</summary>
    public bool HasNext => TuneStart(1) is not null || Index is { } i && NextIndex(i) is not null;

    private int? NextIndex(int i) => i + 1 < _queue.Count ? i + 1 : Repeat == RepeatMode.All && _queue.Count > 0 ? 0 : null;

    /// <param name="startAt">Seconds into the track (carrying on from another device); not logged as a new play.</param>
    /// <param name="play">False: load it paused at <paramref name="startAt"/>.</param>
    /// <param name="samePlay">The playing track goes on in another stream: its play neither ends nor starts.</param>
    private void Load(int i, double startAt = 0, bool play = true, bool samePlay = false)
    {
        // Another track, or the same one again: the play before ends here. Part-way (carrying on from another
        // device) starts no new play: the device it came from logged and reported it.
        if (!samePlay) _plays.End();
        PlayingHere();
        var gen = ++_generation;
        ClearLoaded();
        Index = i;
        Position = startAt;
        _pendingStart = startAt > 0 || !play || samePlay ? new PendingStart(startAt, play, samePlay) : null;
        if (_pendingStart is not null) Paused = !play;
        if (samePlay) _engine.SetPause(true); // the place left behind is silent at once
        _awaitingFile = true;
        _cutAt = null;
        if (!samePlay) Duration = _queue[i].Track.DurationInSeconds;
        Error = null;
        Buffering = true;
        StartAudio(startAt);
        _loaded = [];
        var item = _queue[i];
        Changed();
        Start().Forget();
        _played.Add(item.Track.Id);
        LineUpAuto();
        if (startAt <= 0 && !samePlay) _plays.Start(item);
        return;

        async Task Start()
        {
            Source? source;
            double at;
            do
            {
                at = _pendingStart?.At ?? 0;
                source = await LinkToPlay(item.Track, at, gen);
                if (source is null || gen != _generation) return;
            }
            while (source.Parts && _pendingStart is { } moved && (int)moved.At != (int)at); // a seek meanwhile
            if (source.Parts && _pendingStart is { } start)
            {
                // A converted stream begins at a whole second: it plays from there, with no seek
                at = source.Start > 0 ? source.Start : Math.Floor(Within(item.Track, start.At));
                _pendingStart = start with { At = at };
                Position = at;
                StartAudio(at);
            }
            var before = StreamStart;
            _source = source;
            _has = 0;
            if (StreamStart != before) LoopFile();
            // Starting part-way or paused: hold it paused until the file has loaded, then seek (Handle, FileLoaded).
            var held = _pendingStart is not null;
            if (held) _engine.SetPause(true);
            _engine.Replace(source.Url);
            _ended = false;
            if (!held) _engine.SetPause(false);
            // The engine reports pause only when it changes; after a failed track it may already be unpaused.
            Paused = _pendingStart is { Play: false };
            _loaded = [Index ?? i]; // a queue edit may have moved the track while its link was on the way
            ShowLoaded();
            AppendNext(gen);
        }
    }

    /// <summary>Queues the following track in the engine so it starts gaplessly.</summary>
    private void AppendNext(int gen)
    {
        if (Index is not { } i || NextIndex(i) is not { } n) return;
        // The player starts such a track again itself (EndFile): the engine must have nothing to go on to
        if (Repeat == RepeatMode.One && StreamStart > 0) return;
        var track = _queue[n].Track;
        Append().Forget();
        return;

        async Task Append()
        {
            Source? source;
            try
            {
                source = await Link(track);
            }
            catch (CoralApiException e)
            {
                // What plays now goes on. When it ends, the next track asks again (Handle, Idle).
                Console.Error.WriteLine($"[Coral] no link yet for the next track {track.Id}: {e.Message}");
                return;
            }
            if (source is null || gen != _generation || Index != i || _loaded is not [var only] || only != i) return;
            _engine.Append(source.Url);
            _nextSource = source;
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

    /// <summary>Shows new tags on the queue's entries. The entries, the sound and the position stay as they are.</summary>
    public void ShowNew(IReadOnlyList<SimpleTrackDto> tracks)
    {
        var fresh = tracks.ToDictionary(t => t.Id);
        var changed = false;
        for (var i = 0; i < _queue.Count; i++)
        {
            if (!fresh.TryGetValue(_queue[i].Track.Id, out var track) || Same(_queue[i].Track, track)) continue;
            _queue[i] = _queue[i] with { Track = track };
            changed = true;
        }
        if (changed) Changed();

        // A record compares its lists by reference
        static bool Same(SimpleTrackDto a, SimpleTrackDto b) =>
            a == b with { Artists = a.Artists, Genres = a.Genres } && a.Artists.SequenceEqual(b.Artists) && a.Genres.SequenceEqual(b.Genres);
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
        // From another device the same id can be there twice: its first place counts.
        var rank = new Dictionary<Guid, int>();
        foreach (var id in _unshuffled) rank.TryAdd(id, rank.Count);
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

    private sealed record ItemRank(QueueItem Item, int Rank, int Offset);

    /// <param name="Parts">An HLS stream, which can grow while it plays: mpv knows only the parts it has read so far.</param>
    /// <param name="Start">Where the stream begins, in seconds of the track.</param>
    private sealed record Source(Uri Url, bool Parts = false, int Start = 0);

    private int StreamStart => _source?.Start ?? 0;

    /// <summary>
    /// mpv has no sound for this time: it is before the stream's start, or past what mpv has read. A seek there ends the
    /// track or gets stuck. Up to what it has read, mpv seeks in its own cache, also while the stream grows.
    /// </summary>
    private bool OutsideTheStream(double seconds)
    {
        if (_source is not { Parts: true } source || Current is not { Track.DurationInSeconds: var length }) return false;
        var end = source.Start + _has;
        var whole = length > 0 && end >= length - 1;
        return seconds < source.Start || seconds >= end && !whole;
    }

    /// <summary>The time, or the track's last second when it is later: a stream can't begin at the end.</summary>
    private static double Within(SimpleTrackDto track, double at) =>
        track.DurationInSeconds > 0 ? Math.Min(at, Math.Max(0, track.DurationInSeconds - 1)) : at;

    /// <summary>
    /// Repeat one: mpv loops the file, gapless. A stream that begins part-way would loop to there, so the player loads
    /// the track again at its end.
    /// </summary>
    private void LoopFile() => _engine.SetLoopFile(Repeat == RepeatMode.One && StreamStart == 0);

    /// <summary>Where the track plays from: a file on this computer, or a link the server gives.</summary>
    /// <param name="at">Where it will play, in seconds: a converted stream may begin there.</param>
    private async Task<Source?> Link(SimpleTrackDto track, double at = 0)
    {
        _given.Remove(track.Id);
        if (LocalFile?.Invoke(track.Id) is { } file)
        {
            _given[track.Id] = file;
            return new Source(new Uri(file));
        }
        if (ThisComputer is { } onThisComputer)
        {
            try
            {
                if (await onThisComputer.FileOf(track.Id) is { } path && File.Exists(path)) return new Source(new Uri(path));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.Error.WriteLine($"[Coral] file of {track.Id}: {e.Message}");
            }
        }
        if (_api() is not { } api) return null;
        // Original: the stored file, which mpv plays as is (any codec). A bitrate: AAC over HLS, encoded as it plays
        // (the server only converts lossless sources), like the iOS app.
        var stream = Bitrate is { } br
            ? await api.Stream(track.Id, "hls:fmp4", $"aac:{br}", (int)Within(track, at))
            : await api.Stream(track.Id, "original", "original");
        return Rebase(ThisComputer?.RunningServer ?? api.Base, stream.Link) is { } url ? new Source(url, Bitrate is not null, stream.Start) : null;
    }

    /// <summary>
    /// A stream from the track's start can still be growing (a copied track). Until its playlist has the end mark, mpv
    /// can't seek past what it has read, also when the time is listed. A file just opened has read almost nothing: to
    /// start part-way, wait for the end mark.
    /// </summary>
    private async Task UntilComplete(Source source, int gen)
    {
        while (gen == _generation && _pendingStart is { At: >= 1 } && _api() is { } api)
        {
            if ((await api.StreamPlaylist(source.Url)).Contains("#EXT-X-ENDLIST")) return;
            await Task.Delay(TimeSpan.FromSeconds(0.5), _time);
        }
    }

    /// <summary>The link of the track to play now. Without one the player stops and says why, and asks again when the server is away.</summary>
    private async Task<Source?> LinkToPlay(SimpleTrackDto track, double at, int gen)
    {
        try
        {
            var source = await Link(track, at);
            if (source is { Parts: true, Start: 0 }) await UntilComplete(source, gen);
            return source;
        }
        catch (CoralApiException e)
        {
            if (gen != _generation) return null; // another track loads by now
            Error = e.Unreachable ? ServerAway : e.Message;
            Buffering = false;
            var play = _pendingStart?.Play ?? (_awaitingFile || !Paused);
            // Nothing is playing now, so the transport shows Play, not a Pause stuck at 0:00 (the last track, if
            // any, stops too; a retry that works starts playback again through Load).
            _engine.Stop();
            _engine.SetPause(true);
            Paused = true;
            Console.Error.WriteLine($"[Coral] no link for {track.Id} “{track.Title}”: {e.Message}");
            if (e.Unreachable && RetriesHere())
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                // Where it was: music that came back paused at the start doesn't begin to play by itself.
                if (gen == _generation && Error is not null && RetriesHere() && Index is { } i) Load(i, Position, play, FailedInSamePlay);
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
        if (Remote is not null)
        {
            // Another device plays; this engine was halted and its late events mustn't touch the state shown.
            if (e is EngineEvent.Idle idle) _idle = idle.IsIdle;
            return;
        }
        // Also a replaced file's end: what comes after it is the next file's.
        if (e is EngineEvent.EndFile) _cached = null;
        switch (e)
        {
            // The engine is held until the file has loaded: the player shows what the user picked.
            case EngineEvent.Pause when _pendingStart is not null:
                break;
            case EngineEvent.Pause p:
                // Idle mpv starts with pause=no: with nothing loaded that isn't playing.
                Paused = p.Paused || Current is null;
                if (p.Paused) _plays.Report();
                break;
            case EngineEvent.TimePos t:
                if (_awaitingFile) break;
                var now = t.Seconds + StreamStart;
                // Repeat one loops the file in mpv: each time round is a new play.
                if (Repeat == RepeatMode.One && Current is { } looped && _plays.LoopedBack(now, Duration))
                    _plays.Start(looped);
                _plays.Heard(now);
                if (Starting && Math.Abs(now - _startingFrom) > 0.05)
                {
                    // Audio is flowing: the report that follows carries this exact position.
                    Position = now;
                    Starting = false;
                    break;
                }
                // Plenty for the seek bar, and keeps bindings quiet.
                if (Math.Abs(now - Position) >= 0.25 || now < Position) Position = now;
                break;
            case EngineEvent.Duration d:
                _has = d.Seconds;
                // mpv's length grows while the server converts the track: the library's counts, when it has one.
                if (d.Seconds > 0 && !(_source is { Parts: true } && Current?.Track.DurationInSeconds > 0)) Duration = StreamStart + d.Seconds;
                ShowLoaded();
                break;
            // Until the new file has loaded, these are the last one's.
            case EngineEvent.Cached cached when !_awaitingFile:
                _cached = cached;
                ShowLoaded();
                break;
            case EngineEvent.Buffering b:
                Buffering = b.IsBuffering;
                if (b.IsBuffering) SayWhyItWaits(_generation).Forget();
                else if (Error == ServerAway) Error = null;
                break;
            case EngineEvent.FileLoaded:
                Buffering = false;
                _awaitingFile = false;
                _ended = false;
                if (_pendingStart is { } start)
                {
                    _pendingStart = null;
                    if (start.At > StreamStart) _engine.Seek(start.At - StreamStart);
                    Position = start.At;
                    if (start.Play)
                    {
                        _engine.SetPause(false);
                        Paused = false;
                    }
                }
                break;
            case EngineEvent.Idle idle:
                _idle = idle.IsIdle;
                if (idle.IsIdle && _loaded.Count <= 1 && Index is { } last && !Buffering && Error is null)
                {
                    // The next track had no link while this one played.
                    if (_ended && NextIndex(last) is { } next)
                    {
                        Load(next);
                        break;
                    }
                    // Played past the end of the queue.
                    _plays.End();
                    _engine.SetPause(true);
                    Paused = true;
                    Position = 0;
                    ClearLoaded();
                }
                break;
            // Nothing is loaded while a track waits for its link.
            case EngineEvent.EndFile { Error: not null } stale when _engine.IsReplaced(stale.Entry) || _loaded.Count == 0:
                Console.Error.WriteLine($"[Coral] ignored an error from a replaced track: {stale.Error}");
                break;
            case EngineEvent.EndFile { Error: null } end when !_engine.IsReplaced(end.Entry) && _loaded.Count > 0:
                if (WasCutOff) LoadFromCut();
                else if (Repeat == RepeatMode.One && StreamStart > 0 && Index is { } again) Load(again);
                else _ended = true;
                break;
            case EngineEvent.EndFile { Error: { } err }:
                // The next track's error can come before the engine says that it is on.
                if (_ended && _loaded.Count > 1) Handle(new EngineEvent.PlaylistPos(1));
                if (Current is { } failed && FindFile is { } find && _given.TryGetValue(failed.Track.Id, out var given)) OpenAgain(failed, find, given, err).Forget();
                else CantPlay(err);
                break;
            case EngineEvent.PlaylistPos pos:
                // The engine moved on to the entry we appended: the next track started on its own.
                if (pos.Index <= 0 || pos.Index >= _loaded.Count) return;
                var n = _loaded[pos.Index];
                if (n >= _queue.Count) return;
                for (var k = 0; k < pos.Index; k++) _engine.RemoveEntry(0);
                _loaded = _loaded.Skip(pos.Index).ToList();
                Index = n;
                _source = _nextSource;
                _has = 0;
                _ended = false;
                Position = 0;
                Duration = _queue[n].Track.DurationInSeconds;
                LoadedPart = null;
                ShowLoaded();
                _played.Add(_queue[n].Track.Id);
                Changed();
                LineUpAuto();
                _plays.Start(_queue[n]);
                AppendNext(_generation);
                break;
        }
    }

    private void ClearLoaded()
    {
        _cached = null;
        LoadedPart = null;
    }

    /// <summary>
    /// A file on this computer is all there, though mpv reads it bit by bit too. After a seek the last part stays until
    /// the engine has loaded something there.
    /// </summary>
    private void ShowLoaded()
    {
        // After the end these can be the next track's, before the engine says that it is on (PlaylistPos).
        if (_ended || _loaded.Count == 0 || _source is null) return;
        if (_source.Url.IsFile)
        {
            LoadedPart = new LoadedRange(0, Duration);
            return;
        }
        if (_cached is not { } cached) return;
        // The position can be a little outside: a seek lands on the frame before or after it.
        var at = Position - StreamStart;
        var i = cached.Ranges.ToList().FindLastIndex(r => r.Start - 1 <= at && at <= r.End + 1);
        if (i < 0) return;
        var toEnd = cached.ToEnd && i == cached.Ranges.Count - 1;
        LoadedPart = new LoadedRange(StreamStart + cached.Ranges[i].Start, toEnd ? Duration : StreamStart + cached.Ranges[i].End);
    }

    private const string ServerAway = "Can’t reach your Coral server. Retrying…";

    /// <summary>
    /// The music ran out in the middle of a track. mpv asks for the rest by itself and goes on when it comes, but it
    /// doesn't say that the server is away.
    /// </summary>
    private async Task SayWhyItWaits(int gen)
    {
        await Task.Delay(TimeSpan.FromSeconds(2), _time);
        if (gen != _generation || !Buffering || Current is not { } current) return;
        try
        {
            await Link(current.Track, StreamStart);
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] the music waits at {Position:0} s: {e.Message}");
            if (e.Unreachable && gen == _generation && Buffering) Error = ServerAway;
        }
    }

    /// <summary>Where the track was cut off last.</summary>
    private double? _cutAt;

    /// <summary>
    /// The track ended well before its length: mpv says that it ended when the server went away. A file can also give a
    /// wrong length, so a second end at the same place is the real one.
    /// </summary>
    private bool WasCutOff => !_awaitingFile && Duration - Position > 5 && !(_cutAt is { } at && Math.Abs(Position - at) < 2);

    /// <summary>Plays on from where the track was cut off, as soon as the server gives a link again.</summary>
    private void LoadFromCut()
    {
        var at = Position;
        Console.Error.WriteLine($"[Coral] {Current?.Track.Id} was cut off at {at:0} of {Duration:0} s");
        // The next track, which mpv goes on with, and its errors.
        _engine.Stop();
        Load(Index!.Value, at, play: !Paused);
        _cutAt = at;
    }

    /// <summary>A downloaded file didn't open. When it has moved, it plays from its new place.</summary>
    private async Task OpenAgain(QueueItem item, Func<Guid, Task<string?>> find, string given, string error)
    {
        var gen = ++_generation;
        // Nothing else plays meanwhile, and the empty engine isn't the end of the queue.
        _loaded = [];
        Buffering = true;
        _engine.Stop();
        var file = await find(item.Track.Id);
        if (gen != _generation || Index is not { } i) return;
        var start = _pendingStart ?? new PendingStart(Position, Play: true);
        if (file is not null && file != given) Load(i, start.At, start.Play);
        else CantPlay(error);
    }

    private void CantPlay(string error)
    {
        // Paused: it stays here, and nothing starts by itself. A PC that wakes up can have no sound device for a
        // moment, and mpv then gives up the paused track too.
        var skip = _pendingStart?.Play ?? !Paused;
        _pendingStart = null;
        Error = skip ? "Can’t play this track · skipping" : "Can’t play this track";
        Buffering = false;
        Console.Error.WriteLine($"[Coral] can't play {Current?.Track.Id}: {error}");
        _plays.End();
        var gen = ++_generation;
        _loaded = [];
        ClearLoaded();
        _engine.Stop();
        _engine.SetPause(true);
        Paused = true;
        if (!skip) return;
        Position = 0;
        SkipLater().Forget();
        async Task SkipLater()
        {
            await Task.Delay(TimeSpan.FromSeconds(2), _time);
            if (gen == _generation && Error is not null) NextTrack();
        }
    }

    // MARK: Play on

    /// <param name="SamePlay">See <see cref="Load"/>.</param>
    private sealed record PendingStart(double At, bool Play, bool SamePlay = false);
    private PendingStart? _pendingStart;

    /// <summary>The load that failed was for the play heard until then, so the next try is too.</summary>
    private bool FailedInSamePlay => _pendingStart is { SamePlay: true };

    /// <summary>Shows another device's playback: queue, position and modes, without playing or sending anything.</summary>
    public void Mirror(PlayerState state)
    {
        Mirroring = true;
        try
        {
            var queueChanged = !_queue.Select(q => q.Id).SequenceEqual(state.Queue.Select(q => q.Id));
            _generation++;
            _loaded = [];
            ClearLoaded();
            _pendingStart = null;
            _awaitingFile = false;
            _queue.Clear();
            _queue.AddRange(state.Queue);
            _unshuffled = state.Unshuffled?.ToList() ?? [];
            Index = state.Index is { } i && i >= 0 && i < _queue.Count ? i : null;
            Duration = Current?.Track.DurationInSeconds ?? 0;
            Position = state.Position;
            Paused = !state.Playing;
            Buffering = false;
            Starting = false;
            Error = null;
            Shuffle = state.Shuffle;
            Repeat = state.Repeat;
            Autoplay = state.Autoplay;
            if (state.Volume is { } v)
            {
                _reportedVolume = v;
                if (!_volumeHeld) Volume = v;
            }
            Context = state.Context;
            Changed();
            if (queueChanged) Reseed();
        }
        finally
        {
            Mirroring = false;
        }
    }

    /// <summary>
    /// This computer's queue, track, position and settings, paused, to carry on after Coral restarts for an update.
    /// Null while another device plays (that device keeps the music) or when nothing is queued.
    /// </summary>
    public PlayerState? Snapshot() => Remote is null && _queue.Count > 0
        ? new PlayerState(_queue.ToList(), Index, false, Position, Shuffle, UnshuffledOrder, Repeat, Autoplay, Volume, Context)
        : null;

    /// <summary>Carries on here from another device's state (TakeOver, Play here): its queue, at its position.</summary>
    public void Resume(PlayerState state)
    {
        Remote = null;
        EndVolumeHold();
        _reportedVolume = null;
        _queue.Clear();
        _queue.AddRange(state.Queue);
        _unshuffled = state.Unshuffled?.ToList() ?? [];
        Mirroring = true;
        try
        {
            Shuffle = state.Shuffle;
            Repeat = state.Repeat;
            Autoplay = state.Autoplay;
            if (state.Volume is { } v) Volume = v;
        }
        finally
        {
            Mirroring = false;
        }
        LoopFile();
        PlayingHere(); // carrying on here: the other device's volume is this computer's now, saved
        Context = state.Context;
        if (state.Index is { } i && i >= 0 && i < _queue.Count) Load(i, state.Position, state.Playing);
        else
        {
            Index = null;
            Changed();
        }
        Reseed();
    }

    /// <summary>
    /// Sign-out: stops playback and forgets the queue, the track, where it was played from, what was played and the
    /// recommendations, so the next user to sign in sees none of it. Shuffle, repeat and volume are this computer's.
    /// </summary>
    public void Reset()
    {
        Remote = null;
        // This computer's own volume shows again; a mirrored one would be saved by the next playback here.
        EndVolumeHold();
        _reportedVolume = null;
        if (!double.IsNaN(_engineVolume)) ShowVolume(_engineVolume);
        _seeding?.Cancel();
        _seeding = null;
        _seed = null;
        Halt();
        _idle = true;
        _awaitingFile = false;
        _queue.Clear();
        _unshuffled = [];
        _played.Clear();
        Index = null;
        Context = null;
        Position = 0;
        Duration = 0;
        Error = null;
        Recommendations = [];
        _seedOf = new Dictionary<Guid, Guid>();
        RecommendationsShown = 10;
        RecommendationsLoaded = false;
        Changed();
    }

    /// <summary>Stops playing here (another device plays now, or sign-out): the play heard here ends and is reported.</summary>
    public void Halt()
    {
        _plays.End();
        _generation++;
        _loaded = [];
        ClearLoaded();
        _pendingStart = null;
        _awaitingFile = false;
        _engine.Stop();
        Paused = true;
        Buffering = false;
        Starting = false;
    }

    /// <summary>Hub commands for the play queue as items (Move by item id): applied here as the active player.</summary>
    public void MoveItem(Guid itemId, Guid? afterItemId)
    {
        var mine = _queue.Where(q => !q.Auto).ToList();
        var from = mine.FindIndex(q => q.Id == itemId);
        if (from < 0) return;
        var item = mine[from];
        mine.RemoveAt(from);
        var to = afterItemId is { } after ? mine.FindIndex(q => q.Id == after) + 1 : 0;
        if (afterItemId is not null && to == 0) return; // unknown anchor: ignored
        Move(from, to);
    }

    public void JumpTo(Guid itemId)
    {
        var i = _queue.FindIndex(q => q.Id == itemId);
        if (i >= 0) Jump(i);
    }

    internal static Coral.Desktop.Api.HubRepeatMode Hub(RepeatMode mode) => mode switch
    {
        RepeatMode.All => Coral.Desktop.Api.HubRepeatMode.All,
        RepeatMode.One => Coral.Desktop.Api.HubRepeatMode.One,
        _ => Coral.Desktop.Api.HubRepeatMode.Off,
    };

    internal static RepeatMode FromHub(Coral.Desktop.Api.HubRepeatMode mode) => mode switch
    {
        Coral.Desktop.Api.HubRepeatMode.All => RepeatMode.All,
        Coral.Desktop.Api.HubRepeatMode.One => RepeatMode.One,
        _ => RepeatMode.Off,
    };

    internal static Coral.Desktop.Api.PlaybackContextDto? Hub(PlaybackContext? context) => context?.Kind switch
    {
        PlaybackContextKind.Album => new(Coral.Desktop.Api.HubContextKind.Album, context.Id),
        PlaybackContextKind.Playlist => new(Coral.Desktop.Api.HubContextKind.Playlist, context.Id),
        PlaybackContextKind.Queue => new(Coral.Desktop.Api.HubContextKind.Other, context.Id),
        PlaybackContextKind.Artist => new(Coral.Desktop.Api.HubContextKind.Artist, context.Id, context.Name),
        PlaybackContextKind.Favourites => new(Coral.Desktop.Api.HubContextKind.Favorites, null),
        PlaybackContextKind.Tracks => new(Coral.Desktop.Api.HubContextKind.Tracks, null),
        PlaybackContextKind.Search => new(Coral.Desktop.Api.HubContextKind.Search, null, context.Name),
        PlaybackContextKind.Other => new(Coral.Desktop.Api.HubContextKind.Other, null, context.Name),
        // The hub has no Radio kind: Other with the seed, no name, as web sends it (#120). FromHub reads it back as null.
        PlaybackContextKind.Radio => new(Coral.Desktop.Api.HubContextKind.Other, context.Id),
        _ => null,
    };

    internal static PlaybackContext? FromHub(Coral.Desktop.Api.PlaybackContextDto? context) => context switch
    {
        { Kind: Coral.Desktop.Api.HubContextKind.Album, Id: { } id } => new(PlaybackContextKind.Album, id),
        { Kind: Coral.Desktop.Api.HubContextKind.Playlist, Id: { } id } => new(PlaybackContextKind.Playlist, id),
        { Kind: Coral.Desktop.Api.HubContextKind.Artist, Id: { } id, Name: var name } => new(PlaybackContextKind.Artist, id, name),
        { Kind: Coral.Desktop.Api.HubContextKind.Favorites } => new(PlaybackContextKind.Favourites, Guid.Empty),
        { Kind: Coral.Desktop.Api.HubContextKind.Tracks } => new(PlaybackContextKind.Tracks, Guid.Empty),
        { Kind: Coral.Desktop.Api.HubContextKind.Search, Name: { Length: > 0 } query } => new(PlaybackContextKind.Search, Guid.Empty, query),
        // A nameless Other (this app's Queue context) has no page here: null, as before.
        { Kind: Coral.Desktop.Api.HubContextKind.Other, Name: { Length: > 0 } source } => new(PlaybackContextKind.Other, Guid.Empty, source),
        _ => null,
    };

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
        Fetch().Forget();
        return;

        async Task Fetch()
        {
            if (_api() is not { } api) return;
            var lists = await Task.WhenAll(seeds.Select(async s =>
            {
                try { return Recommend.MoreLikeThis(await api.RecommendationsForTrack(s.Id, cts.Token), s); }
                catch (OperationCanceledException) { return []; }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"[Coral] more like this: {(e is CoralApiException ? e.Message : e)}");
                    return [];
                }
            }));
            if (cts.IsCancellationRequested || _seed != key) return;
            var seedOf = new Dictionary<Guid, Guid>();
            var bestRank = new Dictionary<Guid, int>();
            for (var k = 0; k < lists.Length; k++) // newest seed first, so a tie keeps it
                for (var r = 0; r < lists[k].Count; r++)
                    if (!bestRank.TryGetValue(lists[k][r].Id, out var best) || r < best)
                    {
                        bestRank[lists[k][r].Id] = r;
                        seedOf[lists[k][r].Id] = seeds[k].Id;
                    }
            _seedOf = seedOf;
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
        if (Remote is not null || Mirroring) return;
        if (!AutoOn || Index is not { } i || i != _queue.Count - 1) return;
        var t = Recommendations.FirstOrDefault(r => !_played.Contains(r.Id) && r.Id != _queue[i].Track.Id);
        if (t is not null)
        {
            _queue.Add(new QueueItem(t, null, Auto: true, Seed: Seeded(t.Id)));
            Changed();
            if (_loaded.Count > 0) RefreshNext();
            return;
        }
        if (!RecommendationsLoaded || _seed == _queue[i].Track.Id.ToString()) return;
        // Ran out: more like what's playing now.
        var now = _queue[i].Track;
        _seed = now.Id.ToString();
        More().Forget();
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
                var seedOf = new Dictionary<Guid, Guid>(_seedOf);
                foreach (var f in fresh) seedOf.TryAdd(f.Id, now.Id);
                _seedOf = seedOf;
                Recommendations = Recommendations.Concat(fresh).ToList();
                LineUpAuto();
            }
            catch (CoralApiException e)
            {
                Console.Error.WriteLine($"[Coral] more like this: {e.Message}");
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
}
