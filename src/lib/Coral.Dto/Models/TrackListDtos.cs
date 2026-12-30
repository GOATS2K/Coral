namespace Coral.Dto.Models;

/// <summary>How the Tracks page sorts. Ties go by title.</summary>
public enum TrackSort
{
    Title,
    Artist,
    Album,
    /// <summary>The music file's own modified date, newest first.</summary>
    Modified,
    /// <summary>Slowest first. Tracks without a BPM come last.</summary>
    Bpm,
    /// <summary>
    /// 1A, 1B, 2A and so on, slowest first in each key. With a seed: its own key, one and two steps up the Camelot
    /// wheel, one down, its relative major or minor, then the other keys, and what sounds most like the seed first in each.
    /// </summary>
    Key,
    /// <summary>What sounds most like the seed first. Without a seed it is Title.</summary>
    Alike,
}

/// <summary>Which tracks the Tracks list has, next to Find.</summary>
public record TrackFilter
{
    /// <summary>Camelot keys ("8A"). Empty: any key.</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];
    /// <summary>The slowest BPM. A track at half or double the tempo is in the range too: 87 mixes with 174.</summary>
    public double? BpmFrom { get; init; }
    public double? BpmTo { get; init; }
    /// <summary>The track the list starts from: it is left out, and a song on several releases is there once.</summary>
    public Guid? Seed { get; init; }

    public bool IsEmpty => Keys.Count == 0 && BpmFrom == null && BpmTo == null && Seed == null;
}

/// <summary>One page of the Tracks list, in the asked sort and Find.</summary>
public class TrackPageDto
{
    /// <summary>How many tracks the whole list has, with this Find.</summary>
    public int Total { get; init; }
    public List<SimpleTrackDto> Tracks { get; init; } = new();
}

/// <summary>The order of releases when a label, genre, year or the compilations play: as the page shows them.</summary>
public enum ReleaseOrder
{
    Newest,
    Oldest,
}
