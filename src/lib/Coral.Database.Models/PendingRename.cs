namespace Coral.Database.Models;

/// <summary>A rename that waits until the file is free (it was playing or in use on Windows). It counts as done.</summary>
public class PendingRename : BaseTable
{
    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;

    /// <summary>The full path the file gets.</summary>
    public string TargetPath { get; set; } = null!;
}
