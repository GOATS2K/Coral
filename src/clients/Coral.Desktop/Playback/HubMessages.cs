using System.Security.Cryptography;
using Coral.Desktop.Api;

namespace Coral.Desktop.Playback;

/// <summary>
/// Reads what the playback hub sent before anything uses it: a missing list is empty, an empty entry is left out, and no
/// two queue entries share an id. A message without what it is about throws <see cref="InvalidDataException"/>.
/// </summary>
internal static class HubMessages
{
    public static IReadOnlyList<PlaybackDeviceDto> Read(IReadOnlyList<PlaybackDeviceDto>? devices) => Present(devices);

    public static PlaybackStateDto Read(PlaybackStateDto? state) => state is null
        ? throw new InvalidDataException("No state.")
        : state.Interlude is { } i && !IsWhole(i.Track) ? state with { Interlude = null } : state;

    /// <summary>What the player shows of a track. Without it, the track is one the server doesn't have.</summary>
    private static bool IsWhole(SimpleTrackDto? t) => t is { Title: not null, Album.Name: not null, Artists: { } artists } && artists.All(a => a?.Name is not null);

    public static PlaybackQueueDto Read(PlaybackQueueDto? queue)
    {
        if (queue is null) throw new InvalidDataException("No queue.");
        var seen = new Dictionary<Guid, int>();
        return queue with
        {
            Items = Present(queue.Items).Select(i =>
            {
                var copy = seen[i.ItemId] = seen.GetValueOrDefault(i.ItemId) + 1;
                var entry = IsWhole(i.Track) ? i : i with { Track = null };
                return copy == 1 ? entry : entry with { ItemId = CopyId(i.ItemId, copy), IsCopy = true };
            }).ToList(),
        };
    }

    public static PlaybackCommandDto Read(PlaybackCommandDto? command) => command is null
        ? throw new InvalidDataException("No command.")
        : command with { Tracks = command.Tracks is null ? null : Present(command.Tracks).Where(IsWhole).ToList() };

    /// <summary>The id of the second, third... entry with one id: the same each time the queue comes.</summary>
    private static Guid CopyId(Guid id, int copy) => new(SHA256.HashData([..id.ToByteArray(), ..BitConverter.GetBytes(copy)]).AsSpan(0, 16));

    private static List<T> Present<T>(IReadOnlyList<T>? list) where T : class => (list ?? []).Where(x => (T?)x is not null).ToList();
}
