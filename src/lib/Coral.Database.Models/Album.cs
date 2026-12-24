namespace Coral.Database.Models;

public enum AlbumType
{
    // 1-2 tracks
    Single,
    // 2-4 tracks
    EP,
    // 4 - 9 tracks
    MiniAlbum,
    // 10+ tracks
    Album,
    // Releases with 4 or more different artists
    Compilation
}

public class Album : BaseTable
{
    public string Name { get; set; } = null!;
    public List<ArtistWithRole> Artists { get; set; } = null!;

    /// <summary>The same credits as Artists, with their order. Sort by AppearanceOrder when showing them.</summary>
    public List<AlbumArtist> ArtistLinks { get; set; } = null!;

    /// <summary>The album artist tag exactly as it is in the album's first track. Null when absent or not yet read.</summary>
    public string? AlbumArtistTag { get; set; }

    /// <summary>
    /// With the name, year and totals, what makes tracks one album (see AlbumIdentity in Coral.Services): its album
    /// artist, else its folder, else its artist. A joined album's (AlbumJoins) starts with "join:".
    /// </summary>
    public string? GroupKey { get; set; }

    /// <summary>A compilation by its tags (album artist "Various Artists" or the compilation flag).</summary>
    public bool IsCompilation { get; set; }
    public List<Track> Tracks { get; set; } = null!;
    public AlbumType? Type { get; set; }

    public int? ReleaseYear { get; set; }
    /// <summary>
    /// "2021", "2021-05" or "2021-05-14": as much of the release date as its tracks' tags have (AlbumReleaseInfo).
    /// Albums are grouped by ReleaseYear alone. A date that can't exist gives its year here and leaves ReleaseYear
    /// as ATL reads it.
    /// </summary>
    public string? ReleaseDate { get; set; }
    public int? DiscTotal { get; set; }
    public int? TrackTotal { get; set; }
    public string? CoverFilePath { get; set; }
    public Guid? LabelId { get; set; }
    public RecordLabel? Label { get; set; }
    public string? CatalogNumber { get; set; }
    public string? Upc { get; set; }

    public Artwork? Artwork { get; set; }

    /// <summary>Every user's favourite of the album; queries see only the signed-in user's (a query filter).</summary>
    public List<FavoriteAlbum> Favorites { get; set; } = new();

    public string SearchText { get; set; } = string.Empty;
}