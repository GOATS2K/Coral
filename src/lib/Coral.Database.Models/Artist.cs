namespace Coral.Database.Models;

public class Artist : BaseTable
{
    public string Name { get; set; } = null!;
    public List<ArtistWithRole> Roles { get; set; } = null!;
    /// <summary>Every user's favourite of the artist; queries see only the signed-in user's (a query filter).</summary>
    public List<FavoriteArtist> Favorites { get; set; } = new();

    public string SearchText { get; set; } = string.Empty;
}