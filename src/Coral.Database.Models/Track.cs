namespace Coral.Database.Models;

public class Track : BaseTable
{
    public int? TrackNumber { get; set; }
    public int? DiscNumber { get; set; }
    /// <summary>The track's 0-based position in its album, set after each scan (AlbumTrackOrder).</summary>
    public int SortIndex { get; set; }
    public int DurationInSeconds { get; set; }

    public string Title { get; set; } = null!;
    public List<ArtistWithRole> Artists { get; set; } = null!;

    /// <summary>The same credits as Artists, with their order. Sort by AppearanceOrder when showing them.</summary>
    public List<TrackArtist> ArtistLinks { get; set; } = null!;

    /// <summary>The artist tag exactly as it is in the file, e.g. "Pola &amp; Bryson". Null until read.</summary>
    public string? ArtistTag { get; set; }
    public Guid AlbumId { get; set; }
    public Album Album { get; set; } = null!;
    /// <summary>The first genre the genre tag lists.</summary>
    public Guid? GenreId { get; set; }
    public Genre? Genre { get; set; }

    /// <summary>Every genre the genre tag lists, Genre first. Sort GenreLinks by AppearanceOrder when showing them.</summary>
    public List<Genre> Genres { get; set; } = null!;
    public List<TrackGenre> GenreLinks { get; set; } = null!;

    public string? Comment { get; set; }
    public string? Isrc { get; set; }

    public Guid AudioFileId { get; set; }
    public AudioFile AudioFile { get; set; } = null!;

    public string SearchText { get; set; } = string.Empty;

    public override string ToString()
    {
        var artistString = string.Join(", ", Artists.Where(a => a.Role == ArtistRole.Main).Select(a => a.Artist.Name));
        var releaseYear = Album.ReleaseYear != null ? $"({Album.ReleaseYear})" : "";
        var label = Album.Label != null ? $"({Album.Label.Name} - {Album.CatalogNumber})" : "";
        return $"{artistString} - {Title} - {Album.Name} {releaseYear} {label}";
    }
}
