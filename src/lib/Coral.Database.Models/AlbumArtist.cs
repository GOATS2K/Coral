namespace Coral.Database.Models;

/// <summary>A credit on an album: one artist in one role, in the order it first appears on the album's tracks.</summary>
public class AlbumArtist
{
    public Guid AlbumsId { get; set; }
    public Album Album { get; set; } = null!;

    public Guid ArtistsId { get; set; }
    public ArtistWithRole ArtistWithRole { get; set; } = null!;

    /// <summary>
    /// Where the credit first appears, counting from 0, going through the album's tracks by disc and track number
    /// and through each track's credits in their <see cref="TrackArtist.AppearanceOrder"/>.
    /// </summary>
    public int AppearanceOrder { get; set; }
}
