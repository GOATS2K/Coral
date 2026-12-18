using Coral.Database.Models;

namespace Coral.Dto.Models;

/// <summary>
/// Like or Dislike a recommended track. Set exactly one of <see cref="SeedTrackId"/> (the track it was recommended
/// from: More like this, autoplay, radio) or <see cref="PlaylistId"/> (playlist recommendations).
/// </summary>
public record SetTrackRatingDto
{
    public TrackRatingValue Rating { get; set; }
    public TrackRatingSource Source { get; set; }
    public Guid? SeedTrackId { get; set; }
    public Guid? PlaylistId { get; set; }
}

/// <summary>The playlist a rated track was recommended for.</summary>
public record RatingPlaylistDto(Guid Id, string Name);

/// <summary>A user's Like or Dislike for a recommended track, with what it was recommended from.</summary>
public record TrackRatingDto
{
    public SimpleTrackDto Track { get; set; } = null!;

    /// <summary>The artwork of the track's album, or null when it has none.</summary>
    public ArtworkDto? Artworks { get; set; }

    public TrackRatingValue Rating { get; set; }
    public TrackRatingSource Source { get; set; }

    /// <summary>The seed track, for More like this, autoplay and radio. Null for playlist recommendations.</summary>
    public SimpleTrackDto? SeedTrack { get; set; }

    /// <summary>The playlist, for playlist recommendations. Null otherwise.</summary>
    public RatingPlaylistDto? Playlist { get; set; }

    /// <summary>When it was last rated.</summary>
    public DateTime RatedAt { get; set; }
}
