namespace Coral.Database.Models;

public class Genre : BaseTable
{
    public string Name { get; set; } = null!;
    /// <summary>Tracks with this as their first genre.</summary>
    public List<Track> Tracks { get; set; } = null!;

    /// <summary>Tracks whose genre tag lists this genre anywhere.</summary>
    public List<Track> TaggedTracks { get; set; } = null!;
}