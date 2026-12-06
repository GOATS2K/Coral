namespace Coral.Database.Models;

/// <summary>
/// A data migration this install has had applied (see IDataMigration in Coral.Services): one-time work on the
/// database's content, recorded so it never runs twice.
/// </summary>
public class DataMigration
{
    /// <summary>The migration's Id, "yyyy_MM_dd_NN_Name".</summary>
    public string Id { get; set; } = null!;

    public DateTime AppliedAt { get; set; }
    public long DurationMs { get; set; }

    /// <summary>The Coral version that applied it.</summary>
    public string AppVersion { get; set; } = null!;
}
