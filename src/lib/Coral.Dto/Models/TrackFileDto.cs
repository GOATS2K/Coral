namespace Coral.Dto.Models;

/// <summary>Where a track's audio file is on the server's disk. Admins only.</summary>
public record TrackFileDto
{
    /// <summary>The full path of the file, as the server sees it.</summary>
    public required string Path { get; init; }
}
