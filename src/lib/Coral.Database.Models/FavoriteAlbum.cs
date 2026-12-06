namespace Coral.Database.Models;

public class FavoriteAlbum :  BaseTable
{
    public Guid AlbumId { get; set; }
    public Album Album { get; set; } = null!;

    /// <summary>Whose favourite it is: every user has their own.</summary>
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
}