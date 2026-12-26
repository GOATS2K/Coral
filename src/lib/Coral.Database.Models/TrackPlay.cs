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

    /// <summary>
    /// The track this play was recommended from (More like this, autoplay, track radio), if any. Separate from
    /// <see cref="PlaylistId"/>. At most one of this and <see cref="SeedPlaylistId"/> is set. Set to null if the
    /// track is deleted.
    /// </summary>
    public Guid? SeedTrackId { get; set; }
    public Track? SeedTrack { get; set; }

    /// <summary>
    /// The playlist this track was suggested for (playlist recommendations), if any. Set to null if the playlist is
    /// deleted.
    /// </summary>
    public Guid? SeedPlaylistId { get; set; }
    public Playlist? SeedPlaylist { get; set; }

    /// <summary>What Coral knows of this play at Last.fm. Null: not sent.</summary>
    public ScrobbleState? Scrobble { get; set; }
}

public enum ScrobbleState
{
    /// <summary>Sent, with no answer yet. After a timeout or a stop, Coral asks Last.fm if it has the play.</summary>
    Sending = 1,
    /// <summary>Last.fm has it or doesn't want it. Never sent again.</summary>
    Done = 2,
}
