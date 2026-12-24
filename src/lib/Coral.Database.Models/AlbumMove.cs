namespace Coral.Database.Models;

/// <summary>
/// A track that a scan or a regroup moved to another album, saved with the move. At the end the old album's id and
/// favourites follow most of its tracks (<see cref="AlbumRedirect"/>), and these rows go. After a crash the next scan
/// or regroup finds them and does it then. No foreign keys: either album can go first.
/// </summary>
public class AlbumMove
{
    public Guid Id { get; set; }
    public Guid FromAlbumId { get; set; }
    public Guid ToAlbumId { get; set; }
    public Guid TrackId { get; set; }
}
