namespace Coral.Database.Models;

public class FavoriteAlbum :  BaseTable
{
    public Guid AlbumId { get; set; }
    public Album Album { get; set; } = null!;

    /// <summary>Whose favourite it is: every user has their own.</summary>
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>
    /// The favourite came from another album, and that album is one again (AlbumRedirect.FavoritedBy). It stays while
    /// this album has tracks, and doesn't follow them to a third album after that.
    /// </summary>
    public bool WentBack { get; set; }
}