namespace Coral.Database.Models;

/// <summary>
/// One playback of a track by a user (playback history).
/// </summary>
public class TrackPlay : BaseTable
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;

    /// <summary>
    /// The device the track was played on, if known. Set to null if the device is removed.
    /// </summary>
    public Guid? DeviceId { get; set; }
    public Device? Device { get; set; }

    /// <summary>
    /// When playback started (UTC).
    /// </summary>
    public DateTime PlayedAt { get; set; }

    /// <summary>
    /// The playlist the track was played from, if any. Set to null if the playlist is deleted.
    /// </summary>
    public Guid? PlaylistId { get; set; }
    public Playlist? Playlist { get; set; }
}
