using Coral.Database.Models;

namespace Coral.Dto.Models;

/// <summary>A link to an album, for admins. The address is /share/{token} on the server's web app.</summary>
public record SharedLinkDto
{
    public required Guid Id { get; init; }
    public required string Token { get; init; }
    public required SimpleAlbumDto Album { get; init; }
    public required bool Downloads { get; init; }
    /// <summary>7 or 30, as picked. Null: the link never ends.</summary>
    public int? Days { get; init; }
    public DateTime? EndsAt { get; init; }
}

/// <param name="Days">7 or 30. Null: the link never ends.</param>
public record CreateSharedLinkRequest(Guid AlbumId, bool Downloads, int? Days);

/// <param name="Days">7 or 30, counted from now when it changes. Null: the link never ends.</param>
public record ChangeSharedLinkRequest(bool Downloads, int? Days);

/// <summary>What a visitor sees of a shared album. Only that: no id of Coral's, and nothing of the library.</summary>
public record SharedAlbumDto
{
    public required string Name { get; init; }
    public required List<string> Artists { get; init; }
    public AlbumType? Type { get; init; }
    public required int ReleaseYear { get; init; }
    public string? ReleaseDate { get; init; }
    public ArtworkDto? Artworks { get; init; }
    public required bool Downloads { get; init; }
    public required List<SharedTrackDto> Tracks { get; init; }
}

public record SharedTrackDto
{
    /// <summary>The track's key in this link's addresses.</summary>
    public required Guid Key { get; init; }
    public required string Title { get; init; }
    public required int DurationInSeconds { get; init; }
    public required int TrackNumber { get; init; }
    public required int DiscNumber { get; init; }
    public required List<SharedArtistDto> Artists { get; init; }
    public string? Genre { get; init; }
    /// <summary>What a visitor hears: AAC for a lossless file when the link has no downloads.</summary>
    public required AudioFormatDto Format { get; init; }
}

/// <summary>Where a visitor plays a track.</summary>
public record SharedStreamDto
{
    /// <summary>The HLS playlist, an address of this link.</summary>
    public required string Link { get; init; }
    /// <summary>fmp4 or mpegts.</summary>
    public required string Container { get; init; }
    public required string Codec { get; init; }
    /// <summary>Where the stream begins, in seconds of the track.</summary>
    public required int Start { get; init; }
}

public record SharedArtistDto(string Name, ArtistRole Role);
