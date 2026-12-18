namespace Coral.Dto.Models;

/// <summary>The server's version, its commit and the commit's date (Settings › About). Commit and date are null for a build without git.</summary>
public record ServerVersionDto
{
    public required string Version { get; init; }

    /// <summary>The full commit sha; the apps show its first 7 characters.</summary>
    public string? Commit { get; init; }

    public DateTimeOffset? Date { get; init; }

    /// <summary>The newest Coral release ("1.1.0"), checked once a day. Null when unknown, when the check is off or after a failed check.</summary>
    public string? Latest { get; init; }
}
