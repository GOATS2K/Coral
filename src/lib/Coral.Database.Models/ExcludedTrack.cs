namespace Coral.Database.Models;

/// <summary>A track the user asked not to be recommended. Every user has their own list.</summary>
public class ExcludedTrack : BaseTable
{
    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
}
