using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coral.Desktop.Api;

// Remote control ("Play on") hub messages, docs/plans/remote-control-api.md draft 4. Names and fields follow
// Coral.Dto.RemoteControl. Written by hand for their defaults and the tolerant HubContextKind reader:
// generate-models.py skips them (HAND_WRITTEN). The server's PlaybackContextKind and RepeatMode are HubContextKind and
// HubRepeatMode here.

[JsonConverter(typeof(JsonStringEnumConverter<PlaybackDeviceKind>))]
public enum PlaybackDeviceKind { Phone, Tablet, Desktop, Web }

[JsonConverter(typeof(JsonStringEnumConverter<HubRepeatMode>))]
public enum HubRepeatMode { Off, All, One }

/// <summary>Read with <see cref="HubContextKindConverter"/>: a kind this app doesn't know (a future Radio) reads as Other.</summary>
[JsonConverter(typeof(HubContextKindConverter))]
public enum HubContextKind { None, Album, Playlist, Artist, Search, Tracks, Favorites, Discography, Other }

/// <summary>
/// Writes names, as JsonStringEnumConverter does. Reads names (any case) and numbers; anything it doesn't know becomes
/// <see cref="HubContextKind.Other"/> instead of throwing, which would lose the whole hub message (#120).
/// </summary>
public sealed class HubContextKindConverter : JsonConverter<HubContextKind>
{
    public override HubContextKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String when reader.GetString() is { } name && !char.IsAsciiDigit(name.FirstOrDefault())
                && name.FirstOrDefault() != '-' && Enum.TryParse<HubContextKind>(name, ignoreCase: true, out var kind) && Enum.IsDefined(kind):
                return kind;
            case JsonTokenType.Number when reader.TryGetInt32(out var n) && Enum.IsDefined((HubContextKind)n):
                return (HubContextKind)n;
            case JsonTokenType.StartObject or JsonTokenType.StartArray:
                reader.Skip();
                return HubContextKind.Other;
            default:
                return HubContextKind.Other;
        }
    }

    public override void Write(Utf8JsonWriter writer, HubContextKind value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

[JsonConverter(typeof(JsonStringEnumConverter<PlaybackCommandKind>))]
public enum PlaybackCommandKind
{
    Play, Pause, Next, Previous, Seek, JumpTo, PlayTracks, PlayNext, AddToQueue, Remove, Move, PlayInterlude,
    SetShuffle, SetRepeat, SetAutoplay, SetVolume,
}

[JsonConverter(typeof(JsonStringEnumConverter<PlaybackProblemReason>))]
public enum PlaybackProblemReason { NotDownloaded, UnsupportedFormat, NotFound, NeedsUserGesture, Other }

[JsonConverter(typeof(JsonStringEnumConverter<TransferFailureReason>))]
public enum TransferFailureReason { Timeout, Declined, NeedsUserGesture, DeviceOffline }

public sealed record PlaybackDeviceDto(
    Guid Id, string Name, PlaybackDeviceKind Kind, bool IsOnline, bool IsActive, bool CanPlay, bool SupportsVolume,
    DateTimeOffset? LastActiveAt);

public sealed record PlaybackContextDto(HubContextKind Kind, Guid? Id = null, string? Name = null);

public sealed record QueueItemReportDto(Guid ItemId, Guid TrackId, bool Auto = false, Guid? PlaylistId = null, Guid? SeedTrackId = null);

public sealed record QueueItemDto(Guid ItemId, Guid TrackId, bool Auto, Guid? PlaylistId, SimpleTrackDto? Track, Guid? SeedTrackId = null)
{
    /// <summary>Another entry came with the same id: this one's <see cref="ItemId"/> is made up here (HubMessages).</summary>
    [JsonIgnore] public bool IsCopy { get; init; }
}

public sealed record PlaybackQueueDto(long QueueRevision, IReadOnlyList<QueueItemDto> Items);

public sealed record PlaybackStateReportDto(
    Guid? CurrentItemId, QueueItemReportDto? Interlude, bool IsPlaying, int PositionMs, bool Shuffle,
    IReadOnlyList<Guid>? UnshuffledOrder, HubRepeatMode Repeat, bool Autoplay, double? Volume, PlaybackContextDto? Context,
    Guid? TransferId = null);

public sealed record PlaybackStateDto(
    long Revision, Guid? ActiveDeviceId, long QueueRevision, Guid? CurrentItemId, QueueItemDto? Interlude, bool IsPlaying,
    int PositionMs, DateTimeOffset UpdatedAt, DateTimeOffset ServerTime, bool Shuffle, IReadOnlyList<Guid>? UnshuffledOrder,
    HubRepeatMode Repeat, bool Autoplay, double? Volume, PlaybackContextDto? Context);

public sealed record PlaybackSnapshotDto(IReadOnlyList<PlaybackDeviceDto> Devices, PlaybackStateDto State, PlaybackQueueDto Queue);

/// <summary>Tracks: filled in by the server for track commands on their way to the player (remotes send ids only).</summary>
public sealed record PlaybackCommandDto(
    PlaybackCommandKind Kind,
    int? PositionMs = null,
    Guid? ItemId = null,
    Guid? AfterItemId = null,
    IReadOnlyList<Guid>? ItemIds = null,
    IReadOnlyList<Guid>? TrackIds = null,
    int? StartIndex = null,
    PlaybackContextDto? Context = null,
    bool? On = null,
    HubRepeatMode? Repeat = null,
    double? Volume = null,
    IReadOnlyList<SimpleTrackDto>? Tracks = null);

/// <param name="TransferId">Sent back in <see cref="PlaybackStateReportDto.TransferId"/> until this device is the active player.</param>
public sealed record TakeOverDto(PlaybackStateDto State, PlaybackQueueDto Queue, bool Play, Guid TransferId = default);

public sealed record TransferFailedDto(Guid DeviceId, TransferFailureReason Reason, Guid TransferId = default);

public sealed record PlaybackProblemDto(Guid DeviceId, Guid? TrackId, PlaybackProblemReason Reason, string? Message);

public sealed record RenameDeviceRequest
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}
