namespace Coral.Dto.Models;

/// <summary>How the Tracks page sorts. Ties go by title.</summary>
public enum TrackSort
{
    Title,
    Artist,
    Album,
    /// <summary>The music file's own modified date, newest first.</summary>
    Modified,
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
