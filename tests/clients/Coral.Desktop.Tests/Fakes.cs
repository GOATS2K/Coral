using System.Threading.Channels;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Records what the player asks the engine to do; the tests feed it events through Player.Handle.</summary>
internal sealed class FakeEngine : IAudioEngine
{
    private readonly Channel<EngineEvent> _events = Channel.CreateUnbounded<EngineEvent>();
    public List<string> Calls { get; } = [];
    public AudioEntry? Playing { get; private set; }
    public AudioEntry? Next { get; private set; }

    /// <summary>What the engine has: the playing file, then the next one.</summary>
    public List<Uri> Playlist => new[] { Playing, Next }.OfType<AudioEntry>().Select(e => e.Url).ToList();

    public EngineEvent Loaded => new EngineEvent.Loaded(Playing!);
    public EngineEvent Ended => new EngineEvent.Ended(Playing!);
    public EngineEvent RanOut => new EngineEvent.RanOut(Playing!);
    public EngineEvent Failed(string error) => new EngineEvent.Failed(Playing!, error);

    /// <summary>The next entry's turn comes.</summary>
    public EngineEvent GoesOn()
    {
        Playing = Next;
        Next = null;
        return new EngineEvent.Started(Playing!);
    }

    public void Raise(EngineEvent e) => _events.Writer.TryWrite(e);

    public async Task Run(Action<EngineEvent> report)
    {
        await foreach (var e in _events.Reader.ReadAllAsync()) report(e);
    }

    /// <summary>Report loaded files and pause changes, like mpv does (read by <see cref="Player.Run"/>).</summary>
    public bool LoadsFiles { get; init; }

    public void Play(AudioEntry entry, double startAt = 0, bool paused = false)
    {
        Calls.Add($"load {entry.Url.AbsolutePath}{(startAt > 0 ? $" at {startAt}" : "")}{(paused ? " paused" : "")}");
        Playing = entry;
        Next = null;
        if (LoadsFiles) Raise(Loaded);
    }

    public void SetNext(AudioEntry? entry)
    {
        Calls.Add($"next {entry?.Url.AbsolutePath ?? "none"}");
        Next = entry;
    }

    public void Stop() => Calls.Add("stop");
    public void SetPause(bool paused)
    {
        Calls.Add(paused ? "pause" : "play");
        if (LoadsFiles) Raise(new EngineEvent.Paused(paused));
    }
    public void Seek(double seconds) => Calls.Add($"seek {seconds}");
    public void SetRepeatOne(bool repeat) => Calls.Add($"repeat one {repeat}");
    public void SetVolume(double volume) => Calls.Add($"volume {volume}");
    public void Dispose() { }
}

internal static class Make
{
    public static SimpleTrackDto Track(string title, Guid? album = null, string artist = "Artist", int seconds = 200, string? genre = null) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        DurationInSeconds = seconds,
        TrackNumber = 1,
        DiscNumber = 1,
        Album = new SimpleTrackAlbumDto { Id = album ?? Guid.NewGuid(), Name = "Album" },
        Artists = [new ArtistWithRoleDto { Id = Guid.NewGuid(), Name = artist, Favorited = false, Role = ArtistRole.Main }],
        Genre = genre is null ? null : new GenreDto { Id = Guid.NewGuid(), Name = genre },
        Genres = [],
        Favorited = false,
        Format = new AudioFormatDto { SampleRate = 44100, Bitrate = 1000 },
    };

    /// <summary>
    /// An API whose stream links are /hls/{trackId}, and whose recommendations and track radio are empty. Every call the
    /// shell makes on its own (sign-in, sidebar, Settings) has a harmless default here, because an unstubbed NSubstitute
    /// Task comes back null and throws past the shell's catch: <c>Me()</c> is "tester" (an admin with
    /// <paramref name="admin"/>), and playlists, hidden tracks and devices are empty. Tests stub over these when they need other data.
    /// </summary>
    /// <summary>
    /// The Tracks page's list (page and shuffle) over these tracks, as the server answers: sorted by title, Find in the
    /// title, artists and album, and random tracks with no tracks over 20 minutes (empty Find).
    /// </summary>
    public static void ServeTracks(ICoralApi api, IReadOnlyList<SimpleTrackDto> tracks)
    {
        IReadOnlyList<SimpleTrackDto> Found(string find, TrackMix? mix) => tracks
            .Where(t => find.Length == 0 || t.Title.Contains(find, StringComparison.OrdinalIgnoreCase)
                        || t.Album.Name.Contains(find, StringComparison.OrdinalIgnoreCase)
                        || t.Artists.Any(a => a.Name.Contains(find, StringComparison.OrdinalIgnoreCase)))
            .Where(t => mix is null || t.Id != mix.Seed?.Id && (mix.Keys.Count == 0 || mix.Keys.Contains(t.Key?.Camelot)))
            .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ToList();
        api.TrackPage(Arg.Any<TrackSort>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>(), Arg.Any<TrackMix?>())
            .Returns(ci =>
            {
                var list = Found(ci.ArgAt<string>(1), ci.ArgAt<TrackMix?>(5));
                return Task.FromResult(new TrackPageDto { Total = list.Count, Tracks = list.Skip(ci.ArgAt<int>(2)).Take(ci.ArgAt<int>(3)).ToList() });
            });
        api.TrackIds(Arg.Any<TrackSort>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>(), Arg.Any<TrackMix?>())
            .Returns(ci => Task.FromResult<IReadOnlyList<Guid>>(Found(ci.ArgAt<string>(1), ci.ArgAt<TrackMix?>(5)).Skip(ci.ArgAt<int>(2)).Take(ci.ArgAt<int>(3)).Select(t => t.Id).ToList()));
        api.Shuffle(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>(), Arg.Any<TrackMix?>())
            .Returns(ci =>
            {
                var (find, mix) = (ci.ArgAt<string>(0), ci.ArgAt<TrackMix?>(3));
                IReadOnlyList<SimpleTrackDto> picked = Found(find, mix).Where(t => find.Length > 0 || mix is not null || t.DurationInSeconds <= 1200)
                    .OrderBy(_ => Random.Shared.Next()).Take(ci.ArgAt<int>(1)).ToList();
                return Task.FromResult(picked);
            });
    }

    public static ICoralApi Api() => Api(admin: false);

    /// <inheritdoc cref="Api()"/>
    public static ICoralApi Api(bool admin)
    {
        var api = Substitute.For<ICoralApi>();
        // A server on another computer (TEST-NET-3), so downloads are offered.
        api.Base.Returns(new Uri("http://203.0.113.5:5036/"));
        api.Stream(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(new StreamDto
            {
                Link = $"http://localhost:9999/stream/{ci.ArgAt<Guid>(0)}", Delivery = "original", Container = "flac",
                Codec = "flac", SourceCodec = "flac", Transcoded = false, Start = 0,
            }));
        api.RecommendationsForTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        api.RadioForTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        api.Me(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UserDto { Id = Guid.NewGuid(), Username = "tester", Role = admin ? UserRole.Admin : UserRole.User, HasPassword = true }));
        api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>([]));
        api.ExcludedTracks(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ExcludedTrackDto>>([]));
        api.Mixes(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new MixListDto { Mixes = [], Suggested = [], InMixes = [] }));
        api.MixTracks(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<TrackDto>>([]));
        api.MarkMixes(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        api.ReadTracks(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        ServeTracks(api, []);
        // The wizard that adds music: an empty disk, and counts that are done.
        api.RootDirectories(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>([]));
        api.ListDirectories(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>([]));
        api.SystemInfo(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SystemInfoDto { CpuCores = 4, MaxConcurrentInstances = 2, Os = DeviceOs.Linux }));
        api.CountMusic(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => Task.FromResult(new FolderCount { Path = ci.ArgAt<string>(0), Found = 4_009, Done = true }));
        api.Devices(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<DeviceDto>>([]));
        api.LogPlay(Arg.Any<LogPlayRequest>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        api.UpdatePlay(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        api.ServerVersion(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ServerVersionDto
        {
            Version = "0.2.0", Commit = "39acfc7d2b1e4f0a9c8b7a6d5e4f3a2b1c0d9e8f", Date = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero),
        }));
        return api;
    }
}

/// <summary>A playback hub in memory. Register answers with <see cref="Snapshot"/>; pushes go straight to the events.</summary>
internal sealed class FakeHub : Coral.Desktop.Playback.IPlaybackHub
{
    public Coral.Desktop.Playback.IPlaybackHubEvents? Events { get; private set; }
    public PlaybackSnapshotDto Snapshot { get; set; } = FakeHubData.Snapshot([], null);
    public List<PlaybackCommandDto> Commands { get; } = [];
    public List<PlaybackStateReportDto> States { get; } = [];
    public List<IReadOnlyList<QueueItemReportDto>> Queues { get; } = [];
    public List<(Guid Device, bool Play)> Transfers { get; } = [];
    public List<PlaybackProblemDto> Problems { get; } = [];

    public Task Start(Coral.Desktop.Playback.IPlaybackHubEvents events, CancellationToken ct = default)
    {
        Events = events;
        return Task.CompletedTask;
    }

    public bool? CanPlay { get; private set; }
    public int Registers { get; private set; }
    public Task<PlaybackSnapshotDto> Register(bool canPlay, bool supportsVolume)
    {
        CanPlay = canPlay;
        Registers++;
        return Task.FromResult(Snapshot);
    }
    public Task ReportState(PlaybackStateReportDto state) { States.Add(state); return Task.CompletedTask; }
    public Task ReportQueue(IReadOnlyList<QueueItemReportDto> items) { Queues.Add(items); return Task.CompletedTask; }
    public Task Command(PlaybackCommandDto command) { Commands.Add(command); return Task.CompletedTask; }
    public Task Transfer(Guid deviceId, bool play) { Transfers.Add((deviceId, play)); return Task.CompletedTask; }
    public Task DeclineTakeOver(PlaybackProblemReason reason) => Task.CompletedTask;
    public Task ReportProblem(PlaybackProblemDto problem) { Problems.Add(problem); return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal static class FakeHubData
{
    public static PlaybackDeviceDto Device(Guid id, string name, PlaybackDeviceKind kind, bool online = true, bool active = false, bool volume = true,
        DateTimeOffset? lastActive = null) =>
        new(id, name, kind, online, active, CanPlay: true, SupportsVolume: volume, lastActive);

    public static PlaybackQueueDto Queue(IEnumerable<Coral.Desktop.Playback.QueueItem> items, long revision = 1) =>
        new(revision, items.Select(i => new QueueItemDto(i.Id, i.Track.Id, i.Auto, i.Playlist, i.Track, i.Seed)).ToList());

    public static PlaybackStateDto State(long revision, Guid? active, Guid? current, bool playing, int positionMs = 0, long queueRevision = 1,
        PlaybackContextDto? context = null, double? volume = 0.7) =>
        new(revision, active, queueRevision, current, null, playing, positionMs, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, false, null,
            HubRepeatMode.Off, true, volume, context);

    public static PlaybackSnapshotDto Snapshot(IReadOnlyList<PlaybackDeviceDto> devices, PlaybackStateDto? state, PlaybackQueueDto? queue = null) =>
        new(devices, state ?? State(0, null, null, false), queue ?? new PlaybackQueueDto(0, []));
}
