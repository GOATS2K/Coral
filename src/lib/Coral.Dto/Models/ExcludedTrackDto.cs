namespace Coral.Dto.Models;

/// <summary>A track the user asked not to be recommended (Settings › Hidden from recommendations).</summary>
public record ExcludedTrackDto
{
    public SimpleTrackDto Track { get; set; } = null!;

    /// <summary>The artwork of the track's album, or null when it has none.</summary>
    public ArtworkDto? Artworks { get; set; }

    public DateTime ExcludedAt { get; set; }
}
