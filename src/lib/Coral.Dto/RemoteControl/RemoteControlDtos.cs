using Coral.Dto.Models;

namespace Coral.Dto.RemoteControl;

// Remote control ("Play on"): see docs/plans/remote-control-api.md. Sent over the SignalR hub at /hubs/playback.

public enum PlaybackDeviceKind
{
    Phone,
    Tablet,
    Desktop,
    Web
}

public enum RepeatMode
{
    Off,
    All,
    One
}

public enum PlaybackContextKind
{
    None,
    Album,
    Playlist,
    Artist,
    Search,
    Tracks,
    Favorites,
    Discography,
    Other
}

public enum PlaybackCommandKind
{
    Play,
    Pause,
    Next,
    Previous,
    Seek,
    JumpTo,
    PlayTracks,
    PlayNext,
    AddToQueue,
    Remove,
    Move,
    PlayInterlude,
    SetShuffle,
    SetRepeat,
    SetAutoplay,
    SetVolume
}

public enum PlaybackProblemReason
{
    NotDownloaded,
    UnsupportedFormat,
    NotFound,
    NeedsUserGesture,
    Other
}

public enum TransferFailureReason
{
    Timeout,
    Declined,
    NeedsUserGesture,
    DeviceOffline
}

/// <summary>One of the user's signed-in apps, as a place to play music. Lists come most recently active first.</summary>
/// <param name="LastActiveAt">When the device last used the server; null for one the server doesn't know yet.</param>
public record PlaybackDeviceDto(
    Guid Id,
    string Name,
    PlaybackDeviceKind Kind,
    bool IsOnline,
    bool IsActive,
    bool CanPlay,
    bool SupportsVolume,
    DateTimeOffset? LastActiveAt);

/// <summary>"Playing from …". Name is set for Other.</summary>
public record PlaybackContextDto(PlaybackContextKind Kind, Guid? Id = null, string? Name = null);

/// <summary>A queue entry as a player reports it: ids only.</summary>
/// <param name="ItemId">One per entry, so the same track twice is two items.</param>
/// <param name="Auto">Added by autoplay ("More like this"); Up next lists hide these.</param>
/// <param name="PlaylistId">The playlist it was queued from, for play logging.</param>
/// <param name="SeedTrackId">The track it was recommended from (More like this, autoplay), so any device can rate it.</param>
public record QueueItemReportDto(Guid ItemId, Guid TrackId, bool Auto = false, Guid? PlaylistId = null, Guid? SeedTrackId = null);

/// <summary>A queue entry with the track's details, as the server sends it.</summary>
/// <param name="SeedTrackId">The track it was recommended from (More like this, autoplay); null otherwise.</param>
public record QueueItemDto(Guid ItemId, Guid TrackId, bool Auto, Guid? PlaylistId, SimpleTrackDto? Track, Guid? SeedTrackId = null);

/// <summary>The queue, sent when it changes. Its revision matches PlaybackStateDto.QueueRevision.</summary>
public record PlaybackQueueDto(long QueueRevision, List<QueueItemDto> Items);

/// <summary>What the active player reports about itself; the server adds the rest of PlaybackStateDto.</summary>
/// <param name="Interlude">A track playing outside the queue; the queue resumes after it.</param>
/// <param name="PositionMs">The position now.</param>
/// <param name="UnshuffledOrder">Item ids in their order before shuffling; null when shuffle is off.</param>
/// <param name="Volume">0–1, when the device supports volume.</param>
/// <param name="TransferId">
/// While a device isn't the active player yet: the <see cref="TakeOverDto.TransferId"/> it is playing for. A report for
/// a transfer that has ended (timed out, declined) is refused and the device is told to stop. Null for playback the
/// user started on the device itself.
/// </param>
public record PlaybackStateReportDto(
    Guid? CurrentItemId,
    QueueItemReportDto? Interlude,
    bool IsPlaying,
    int PositionMs,
    bool Shuffle,
    List<Guid>? UnshuffledOrder,
    RepeatMode Repeat,
    bool Autoplay,
    double? Volume,
    PlaybackContextDto? Context,
    Guid? TransferId = null);

/// <summary>
/// The user's playback, as every device sees it. While playing, the position now is
/// PositionMs + (now − UpdatedAt); use ServerTime to correct for the device's clock.
/// </summary>
/// <param name="Revision">Grows with every change; drop states older than the one you have.</param>
/// <param name="ActiveDeviceId">The device playing; null when nothing is (the last queue and position stay).</param>
/// <param name="QueueRevision">The queue this state refers to; QueueChanged is always sent before it.</param>
public record PlaybackStateDto(
    long Revision,
    Guid? ActiveDeviceId,
    long QueueRevision,
    Guid? CurrentItemId,
    QueueItemDto? Interlude,
    bool IsPlaying,
    int PositionMs,
    DateTimeOffset UpdatedAt,
    DateTimeOffset ServerTime,
    bool Shuffle,
    List<Guid>? UnshuffledOrder,
    RepeatMode Repeat,
    bool Autoplay,
    double? Volume,
    PlaybackContextDto? Context);

/// <summary>Everything a device needs on (re)connecting.</summary>
public record PlaybackSnapshotDto(List<PlaybackDeviceDto> Devices, PlaybackStateDto State, PlaybackQueueDto Queue);

/// <summary>
/// A command for the active player. Kind says which fields apply: Seek PositionMs; JumpTo ItemId; PlayTracks
/// TrackIds, StartIndex, Context; PlayNext and AddToQueue TrackIds; Remove ItemIds; Move ItemId, AfterItemId (null:
/// to the top); PlayInterlude TrackIds[0]; SetShuffle and SetAutoplay On; SetRepeat Repeat; SetVolume Volume (0–1).
/// Removing the playing item is refused; unknown item ids are ignored.
/// Tracks: on the way to the player, the server adds the details of TrackIds, in their order (unknown ids left
/// out; the player reports those as NotFound). Remotes send ids only.
/// </summary>
public record PlaybackCommandDto(
    PlaybackCommandKind Kind,
    int? PositionMs = null,
    Guid? ItemId = null,
    Guid? AfterItemId = null,
    List<Guid>? ItemIds = null,
    List<Guid>? TrackIds = null,
    int? StartIndex = null,
    PlaybackContextDto? Context = null,
    bool? On = null,
    RepeatMode? Repeat = null,
    double? Volume = null,
    List<SimpleTrackDto>? Tracks = null);

/// <summary>Sent to the transfer target: load this queue, item and position, and play if asked.</summary>
/// <param name="TransferId">Send it back in <see cref="PlaybackStateReportDto.TransferId"/> until this device is the active player.</param>
public record TakeOverDto(PlaybackStateDto State, PlaybackQueueDto Queue, bool Play, Guid TransferId = default);

/// <param name="TransferId">The failed transfer's <see cref="TakeOverDto.TransferId"/>: its target drops that TakeOver if it hasn't started it.</param>
public record TransferFailedDto(Guid DeviceId, TransferFailureReason Reason, Guid TransferId = default);

/// <summary>A device couldn't play a track (TrackId set), or anything in a request (TrackId null).</summary>
public record PlaybackProblemDto(Guid DeviceId, Guid? TrackId, PlaybackProblemReason Reason, string? Message);

/// <summary>Only for generated clients: lists the hub's message types, so their schemas reach openapi.json.</summary>
public record PlaybackHubTypesDto(
    PlaybackCommandDto Command,
    PlaybackStateReportDto StateReport,
    QueueItemReportDto QueueItemReport,
    TakeOverDto TakeOver,
    TransferFailedDto TransferFailed,
    PlaybackProblemDto Problem);

/// <summary>A page that goes away: the hub connection it held.</summary>
public record LeaveRequestDto(string ConnectionId);
