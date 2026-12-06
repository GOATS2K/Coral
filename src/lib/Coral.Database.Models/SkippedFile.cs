namespace Coral.Database.Models;

/// <summary>
/// A file in a library that looks like audio but isn't indexed (no audio in it: a 0-byte or junk file). Scans read it
/// again only when its write time changes, as they do indexed files.
/// </summary>
public class SkippedFile
{
    public Guid Id { get; set; }
    public Guid LibraryId { get; set; }
    public string FilePath { get; set; } = null!;

    /// <summary>The file's write time when it was skipped.</summary>
    public DateTime ModifiedAt { get; set; }
}
