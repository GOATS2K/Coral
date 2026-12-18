namespace Coral.Database.Models;

public enum TrackRatingValue
{
    /// <summary>Like: a good pick for this seed.</summary>
    Up,
    /// <summary>Dislike: a bad pick for this seed. Different from hiding the track (<see cref="ExcludedTrack"/>).</summary>
    Down,
}

/// <summary>Where the rated track was recommended.</summary>
public enum TrackRatingSource
{
    MoreLikeThis,
    Autoplay,
    Radio,
    PlaylistRecommendations,
}

/// <summary>
/// A user's Like or Dislike for a recommended track, for the seed it was recommended from: exactly one of
/// <see cref="SeedTrackId"/> (More like this, autoplay, radio) or <see cref="SeedPlaylistId"/> (playlist
/// recommendations). One per user, track and seed. <see cref="BaseTable.UpdatedAt"/> is when it was last rated.
/// </summary>
public class TrackRating : BaseTable
{
    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public TrackRatingValue Rating { get; set; }
    public TrackRatingSource Source { get; set; }

    public Guid? SeedTrackId { get; set; }
    public Track? SeedTrack { get; set; }

    public Guid? SeedPlaylistId { get; set; }
    public Playlist? SeedPlaylist { get; set; }
}
