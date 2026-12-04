namespace Coral.Database.Models;

/// <summary>A credit on a track: one artist in one role, at its place in the tags.</summary>
public class TrackArtist
{
    public Guid TracksId { get; set; }
    public Track Track { get; set; } = null!;

    public Guid ArtistsId { get; set; }
    public ArtistWithRole ArtistWithRole { get; set; } = null!;

    /// <summary>
    /// Where the credit appears, counting from 0: the artist tag left to right ("Pola &amp; Bryson": Pola 0,
    /// Bryson 1), then artists featured in the title, then remixers in the title.
    /// </summary>
    public int AppearanceOrder { get; set; }
}
