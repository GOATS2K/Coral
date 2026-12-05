using Coral.Dto.Models;

namespace Coral.Dto.History;

/// <summary>
/// A track with how often and when the current user last played it.
/// </summary>
public record PlayedTrackDto
{
    public TrackDto Track { get; init; } = null!;
    public int PlayCount { get; init; }
    public DateTime LastPlayedAt { get; init; }
}
