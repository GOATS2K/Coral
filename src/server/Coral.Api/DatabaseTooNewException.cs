namespace Coral.Api;

/// <summary>The database was migrated by a newer Coral: this build doesn't know some of its migrations.</summary>
public sealed class DatabaseTooNewException(IReadOnlyList<string> unknown)
    : Exception($"The database has migrations this Coral doesn't know: {string.Join(", ", unknown)}")
{
    /// <summary>What the standalone server prints before it exits.</summary>
    public const string Line = "This music library was opened by a newer Coral. Update this server to use it.";

    public IReadOnlyList<string> Unknown { get; } = unknown;
}
