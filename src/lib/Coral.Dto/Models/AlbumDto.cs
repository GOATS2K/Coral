namespace Coral.Dto.Models;

public record AlbumDto : SimpleAlbumDto
{
    public List<SimpleTrackDto> Tracks { get; set; } = null!;
    /// <summary>The distinct genres of the album's tracks.</summary>
    public List<GenreDto> Genres { get; set; } = new();
}