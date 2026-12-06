namespace Coral.Database.Models;

public class FavoriteArtist : BaseTable
{
    public Guid ArtistId { get; set; }
    public Artist Artist { get; set; } = null!;

    /// <summary>Whose favourite it is: every user has their own.</summary>
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
}