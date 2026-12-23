namespace Coral.Api;

/// <summary>The copy of the database before a migration couldn't be made, so the migration didn't run.</summary>
public sealed class DatabaseBackupException(string line, string detail, Exception? inner = null) : Exception($"{line} ({detail})", inner)
{
    public const string NoSpace = "There is not enough space to back up the database. Free some space and start Coral again.";
    public const string Failed = "Coral can’t back up the database before it updates it. The log has the details.";

    /// <summary>What the standalone server prints before it exits: <see cref="NoSpace"/> or <see cref="Failed"/>.</summary>
    public string Line { get; } = line;

    /// <summary>Why, for the log: the free and needed bytes, or the error.</summary>
    public string Detail { get; } = detail;
}
