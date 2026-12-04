namespace Coral.Dto.Models;

public class SimpleTrackDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = null!;
    public int DurationInSeconds { get; set; }
    public int TrackNumber { get; set; }
    public int DiscNumber { get; set; }
    public SimpleTrackAlbumDto Album { get; set; } = null!;
    public List<ArtistWithRoleDto> Artists { get; set; } = null!;
    public GenreDto? Genre { get; init; }
    public bool Favorited { get; set; }
    public AudioFormatDto Format { get; init; } = null!;
}