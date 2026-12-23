namespace Coral.Dto.Models;

/// <summary>How the Tracks page sorts. Ties go by title.</summary>
public enum TrackSort
{
    Title,
    Artist,
    Album,
}

/// <summary>One page of the Tracks list, in the asked sort and Find.</summary>
public class TrackPageDto
{
    /// <summary>How many tracks the whole list has, with this Find.</summary>
    public int Total { get; init; }
    public List<SimpleTrackDto> Tracks { get; init; } = new();
}
