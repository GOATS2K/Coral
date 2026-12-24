namespace Coral.Database.Models;

/// <summary>
/// An album that a join or a split left empty (AlbumJoins), and the album most of its tracks went to. Apps keep album
/// ids (downloads, saved albums), so the old id opens the new album. The old album's own key (name, year, totals,
/// group key) is kept, so a split that makes that album again gives it its old id back. No foreign key: the target can
/// go too, and then its own redirect goes on.
/// </summary>
public class AlbumRedirect
{
    public Guid FromAlbumId { get; set; }
    public Guid ToAlbumId { get; set; }

    public string Name { get; set; } = null!;
    public int? ReleaseYear { get; set; }
    public int? DiscTotal { get; set; }
    public int? TrackTotal { get; set; }
    public string? GroupKey { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>The old album's added date, for when it gets its id back. Null in redirects made before this was kept.</summary>
    public DateTime? AlbumAddedAt { get; set; }

    /// <summary>
    /// The users whose favourite the old album was, for when it gets its id back. Null in redirects made before this
    /// was kept.
    /// </summary>
    public List<Guid>? FavoritedBy { get; set; }

    /// <summary>
    /// The tracks that left the album when it was emptied. The old id only opens an album that has some of them. Null in
    /// redirects of joined albums, and in those made before this was kept.
    /// </summary>
    public List<Guid>? TrackIds { get; set; }
}
