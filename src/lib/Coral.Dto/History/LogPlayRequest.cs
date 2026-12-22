namespace Coral.Dto.History;

public record LogPlayRequest
{
    /// <summary>
    /// A GUID the app makes for this play. Send it to report the listened time later with
    /// PUT api/history/plays/{id}. A second POST with the same id changes nothing.
    /// </summary>
    public Guid? Id { get; init; }

    /// <summary>
    /// The track that was played.
    /// </summary>
    public Guid TrackId { get; init; }

    /// <summary>
    /// When playback started. Defaults to the time the server receives the request.
    /// Set it when sending plays that happened earlier (e.g. while offline).
    /// </summary>
    public DateTimeOffset? PlayedAt { get; init; }

    /// <summary>
    /// The playlist the track was played from, if any. Recently played then lists the playlist rather than the
    /// album. Ignored unless it's one of the user's playlists or Liked Songs.
    /// </summary>
    public Guid? PlaylistId { get; init; }

    /// <summary>
    /// The track this play was recommended from: More like this, autoplay or a track radio. Send at most one of
    /// seedTrackId and seedPlaylistId. Dropped if the track isn't in the library or is the played track.
    /// </summary>
    public Guid? SeedTrackId { get; init; }

    /// <summary>
    /// The playlist this track was suggested for (playlist recommendations). Dropped unless it's one of the user's
    /// playlists or Liked Songs.
    /// </summary>
    public Guid? SeedPlaylistId { get; init; }
}
