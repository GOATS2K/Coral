namespace Coral.Dto.Models;

public record TrackDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = null!;
    public int DurationInSeconds { get; set; }
    public string? Comment { get; set; }
    public int TrackNumber { get; set; }
    public int DiscNumber { get; set; }
    /// <summary>The track's 0-based position in its album: disc, then track number, else file order.</summary>
    public int SortIndex { get; set; }
    public List<ArtistWithRoleDto> Artists { get; set; } = null!;
    public SimpleAlbumDto Album { get; init; } = null!;
    /// <summary>The first genre the track's genre tag lists.</summary>
    public GenreDto? Genre { get; init; }
    /// <summary>Every genre the track's genre tag lists, in order (Genre first).</summary>
    public List<GenreDto> Genres { get; init; } = new();
    public bool Favorited { get; set; }
    public AudioFormatDto Format { get; init; } = null!;

}