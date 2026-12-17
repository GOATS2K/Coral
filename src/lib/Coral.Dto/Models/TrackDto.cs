using Coral.Database.Models;

namespace Coral.Dto.Models;

public record TrackDto
{
    public Guid Id { get; init; }
    public string Title { get; init; } = null!;
    public int DurationInSeconds { get; set; }
    public string? Comment { get; set; }
    public int TrackNumber { get; set; }
    public int DiscNumber { get; set; }
    /// <summary>The track's 0-based position in its album: disc, then track number, else file order.</summary>
    public int SortIndex { get; set; }
    public List<ArtistWithRoleDto> Artists { get; set; } = null!;
    public SimpleAlbumDto Album { get; init; } = null!;
    /// <summary>The first genre the track's genre tag lists.</summary>
    public GenreDto? Genre { get; init; }
    /// <summary>Every genre the track's genre tag lists, in order (Genre first).</summary>
    public List<GenreDto> Genres { get; init; } = new();
    public bool Favorited { get; set; }
    public AudioFormatDto Format { get; init; } = null!;
    /// <summary>
    /// The track's key, as a Camelot code and a traditional name. Null when the file has no key tag and Coral has
    /// not estimated one (tracks analysed before keys were added).
    /// </summary>
    public TrackKeyDto? Key { get; init; }
    /// <summary>
    /// The track's mood scores, each 0 to 1. Null until the track is analysed with the mood models (new and changed
    /// files), and when those models could not be downloaded.
    /// </summary>
    public TrackMoodDto? Mood { get; init; }
    /// <summary>The track's tempo in beats per minute, from its BPM tag or estimated by Coral. Null when unknown.</summary>
    public double? Bpm { get; init; }
    /// <summary>Tag: read from the file's BPM tag (written by a DJ tool). Estimated: estimated by Coral. Null with no BPM.</summary>
    public BpmSource? BpmSource { get; init; }

}