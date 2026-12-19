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

    /// <summary>
    /// How much of the track the user really heard in this play, in seconds (pauses and seeks don't add to it).
    /// Null when the app that logged the play doesn't report it (older apps, plays from before it was stored).
    /// </summary>
    public int? ListenedSeconds { get; set; }
}
