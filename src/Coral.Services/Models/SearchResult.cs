using Coral.Dto.Models;

namespace Coral.Services.Models
{
    /// <summary>Which lists a search fills and pages.</summary>
    public enum SearchType
    {
        /// <summary>Tracks paged by offset/limit; artists, albums and the top result only on offset 0.</summary>
        All,
        Tracks,
        Albums,
        Artists
    }

    public enum SearchResultKind
    {
        Artist,
        Album,
        Track
    }

    /// <summary>The single best match. Exactly one of Artist, Album and Track is set, as Kind says.</summary>
    public record SearchTopResult
    {
        public SearchResultKind Kind { get; init; }
        public SimpleArtistDto? Artist { get; init; }
        public SimpleAlbumDto? Album { get; init; }
        public TrackDto? Track { get; init; }
    }

    public record SearchResult
    {
        /// <summary>Only for type All on offset 0, and null when nothing matched.</summary>
        public SearchTopResult? TopResult { get; init; }

        public List<SimpleArtistDto> Artists { get; init; } = [];
        public List<SimpleAlbumDto> Albums { get; init; } = [];
        public List<TrackDto> Tracks { get; init; } = [];

        /// <summary>How many artists match in all, whatever page this is.</summary>
        public int TotalArtists { get; init; }

        /// <summary>How many albums match in all, whatever page this is.</summary>
        public int TotalAlbums { get; init; }

        /// <summary>How many tracks match in all, whatever page this is.</summary>
        public int TotalTracks { get; init; }
    }
}
