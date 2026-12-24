using Coral.Database.Models;

namespace Coral.Dto.Models
{
    public record SimpleAlbumDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = null!;
        public IEnumerable<SimpleArtistDto> Artists { get; set; } = null!;
        public AlbumType? Type { get; set; }
        public int ReleaseYear { get; set; }
        /// <summary>"2021", "2021-05" or "2021-05-14": as much of the release date as the tags have. Null: unknown.</summary>
        public string? ReleaseDate { get; set; }
        public ArtworkDto? Artworks { get; set; }
        public DateTime CreatedAt { get; set; }
        public bool Favorited { get; set; }
        /// <summary>The album's tracks: a list can keep a release's height before its tracks load.</summary>
        public int TrackCount { get; set; }
        /// <summary>The discs its tracks are on (no disc number counts as disc 1): a list can keep the disc headings' height too.</summary>
        public int DiscCount { get; set; }
    }
}
