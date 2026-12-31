namespace Coral.Database.Models;

/// <summary>
/// A link an admin made to one album: anyone with it can play that album without an account. It belongs to the server,
/// so it stays when its admin goes.
/// </summary>
public class SharedLink : BaseTable
{
    /// <summary>What is in the link: random, and nothing about the album. Kept as it is, so an admin can copy it again.</summary>
    public string Token { get; set; } = null!;

    /// <summary>The only album the link opens. No foreign key: the album can be gone for a while (TrackMemory).</summary>
    public Guid AlbumId { get; set; }

    public bool Downloads { get; set; }

    /// <summary>What the admin picked: the link ends after this many days. Null: never.</summary>
    public int? Days { get; set; }
    public DateTime? EndsAt { get; set; }

    /// <summary>Set by Disable, and cleared by its Undo.</summary>
    public DateTime? DisabledAt { get; set; }

    /// <summary>
    /// Every track the album had since it was shared. The link follows them to another album only when that album has no
    /// other tracks (SharedLinkAlbums).
    /// </summary>
    public List<Guid> TrackIds { get; set; } = [];
}
