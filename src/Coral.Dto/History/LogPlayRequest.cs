namespace Coral.Dto.History;

public record LogPlayRequest
{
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
}
