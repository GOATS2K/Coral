using Coral.Dto.Models;

namespace Coral.Dto.History;

public enum RecentlyPlayedKind
{
    Album,
    Playlist,
}

/// <summary>Something the user played recently: an album, or a playlist they played from.</summary>
public record RecentlyPlayedDto
{
    public RecentlyPlayedKind Kind { get; init; }

    /// <summary>The album's or playlist's id.</summary>
    public Guid Id { get; init; }

    public string Name { get; init; } = null!;

    /// <summary>For an album, its artists in credit order ("Nemy, MISSIN"); for a playlist, "Playlist".</summary>
    public string Subtitle { get; init; } = null!;

    /// <summary>An album's artwork (one item, or none); a playlist's mosaic (up to four).</summary>
    public List<ArtworkDto> Artworks { get; init; } = new();

    /// <summary>When the newest play in it started (UTC).</summary>
    public DateTime LastPlayedAt { get; init; }
}
