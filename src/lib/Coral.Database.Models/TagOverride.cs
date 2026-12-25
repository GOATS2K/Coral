namespace Coral.Database.Models;

/// <summary>
/// A tag changed only in Coral: the scan shows <see cref="Value"/> in place of the file's own value, also after the
/// file's other tags change. <see cref="FileValue"/> is what the file held when the change was made, so the change
/// can be taken back or written to the file later.
/// </summary>
public class TagOverride : BaseTable
{
    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;

    /// <summary>The tag editor's key ("title", "album_artist", "mood").</summary>
    public string Key { get; set; } = null!;

    /// <summary>The value Coral shows; null when the tag is removed in Coral.</summary>
    public string? Value { get; set; }

    /// <summary>The file's own value when the change was made; null when the file had none.</summary>
    public string? FileValue { get; set; }

    /// <summary>
    /// The change goes into the file as soon as it is free (it was playing or in use). Until then Coral shows it as
    /// if it were only in Coral. FileValue tells whether another app changed the tag in the meantime.
    /// </summary>
    public bool WritePending { get; set; }
}
