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
}
