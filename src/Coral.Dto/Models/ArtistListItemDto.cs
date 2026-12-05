namespace Coral.Dto.Models;

/// <summary>An artist in a list (the library's artists, favourite artists).</summary>
public record ArtistListItemDto : SimpleArtistDto
{
    /// <summary>The albums the artist is credited on, in any role (main, guest, remixer) and of any type.</summary>
    public int ReleaseCount { get; set; }

    /// <summary>The artwork of the artist's newest credited album that has artwork; null when none has.</summary>
    public ArtworkDto? Artwork { get; set; }
}

/// <summary>The order of an artist list.</summary>
public enum ArtistSort
{
    /// <summary>Newest first (by id), as the list always was.</summary>
    Default,
    /// <summary>By name, A to Z.</summary>
    Name,
    /// <summary>Most releases first, then by name.</summary>
    Releases,
}
