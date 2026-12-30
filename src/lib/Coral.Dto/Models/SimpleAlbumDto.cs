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
        [System.ComponentModel.Description("The modified date of the album's most recently modified music file. Only in GET /api/albums/all and /api/albums/recently-added, else null.")]
        public DateTime? ModifiedAt { get; set; }
        public bool Favorited { get; set; }
        /// <summary>The album's tracks: a list can keep a release's height before its tracks load.</summary>
        public int TrackCount { get; set; }
        /// <summary>The discs its tracks are on (no disc number counts as disc 1): a list can keep the disc headings' height too.</summary>
        public int DiscCount { get; set; }

        // The API description says where they are empty: Swashbuckle writes [Description] into openapi.json
        private const string Empty = " in the albums of the tracks of GET /api/tracks and of download jobs.";

        /// <summary>The label most of the album's tracks have. Null without one, and in the same albums.</summary>
        /// <remarks>A $ref has no description of its own in OpenAPI 3.0, so LabelDto's says it.</remarks>
        public LabelDto? Label { get; set; }

        [System.ComponentModel.Description("The catalogue number most of the album's tracks have. Null without one, and" + Empty)]
        public string? CatalogNumber { get; set; }

        [System.ComponentModel.Description("The genres of the album's tracks, the one most tracks have first. Empty" + Empty)]
        public List<GenreDto> Genres { get; set; } = new();
    }
}
