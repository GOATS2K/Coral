namespace Coral.Dto.Models;

/// <summary>The server's version, its commit and the commit's date (Settings › About). Commit and date are null for a build without git.</summary>
public record ServerVersionDto
{
    public required string Version { get; init; }

    /// <summary>The full commit sha; the apps show its first 7 characters.</summary>
    public string? Commit { get; init; }

    public DateTimeOffset? Date { get; init; }
}
