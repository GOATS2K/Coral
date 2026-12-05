namespace Coral.Database.Models;

/// <summary>
/// A track's genre, one row per value in its genre tag ("House; Disco" gives two), in the order the tag lists them.
/// Track.Genre stays the first of them.
/// </summary>
public class TrackGenre
{
    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;

    public Guid GenreId { get; set; }
    public Genre Genre { get; set; } = null!;

    /// <summary>The genre's place in the tag, from 0.</summary>
    public int AppearanceOrder { get; set; }
}
