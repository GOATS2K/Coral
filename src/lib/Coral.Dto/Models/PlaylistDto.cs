namespace Coral.Dto.Models;

/// <summary>A playlist as listed: no tracks.</summary>
public record PlaylistSummaryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public string Description { get; set; } = null!;
    public int TrackCount { get; set; }
    public int DurationInSeconds { get; set; }

    /// <summary>The artwork of the first four different albums in the playlist, in playlist order, for a mosaic.</summary>
    public List<ArtworkDto> Artworks { get; set; } = new();

    public DateTime CreatedAt { get; set; }

    /// <summary>When it was renamed or its tracks last changed. Lists are sorted by this, newest first.</summary>
    public DateTime UpdatedAt { get; set; }
}

/// <summary>A playlist with its tracks, in position order.</summary>
public record PlaylistDto : PlaylistSummaryDto
{
    public List<PlaylistTrackDto> Tracks { get; set; } = null!;

    /// <summary>
    /// The entries whose track isn't in Coral now, in position order: their music folder was removed, or its drive is
    /// unplugged. They can't be played, and are in Tracks again when the files are back. Position counts the entries of
    /// both lists. TrackCount and DurationInSeconds are of Tracks alone.
    /// </summary>
    public List<GonePlaylistTrackDto> Gone { get; set; } = [];
}

public record GonePlaylistTrackDto
{
    /// <summary>The entry's id (playlistTrackId).</summary>
    public Guid Id { get; set; }
    public Guid TrackId { get; set; }
    public int Position { get; set; }
    public DateTime AddedAt { get; set; }
    public string Title { get; set; } = null!;
    public string Artist { get; set; } = null!;
    public int DurationInSeconds { get; set; }

    /// <summary>Only the track's file is gone, and not its music folder.</summary>
    public bool FileGone { get; set; }
}

public record PlaylistTrackDto
{
    /// <summary>The entry's id (playlistTrackId): a track can be in a playlist more than once.</summary>
    public Guid Id { get; set; }

    /// <summary>0-based, among all entries: those of Gone too.</summary>
    public int Position { get; set; }

    public DateTime AddedAt { get; set; }
    public SimpleTrackDto Track { get; set; } = null!;

    /// <summary>The artwork of the track's album, or null when it has none.</summary>
    public ArtworkDto? Artworks { get; set; }
}

public record CreatePlaylistRequest(string Name, string? Description = null, List<Guid>? TrackIds = null);

/// <summary>Fields left null are kept.</summary>
public record UpdatePlaylistRequest(string? Name = null, string? Description = null);

/// <summary>Position is where the first track goes (0-based); null appends. Tracks already in the playlist are added again.</summary>
public record AddPlaylistTracksRequest(List<Guid> TrackIds, int? Position = null);

public record SetPlaylistTrackPositionRequest(int Position);

public record FavoritesSummaryDto(int Tracks, int Albums, int Artists);
