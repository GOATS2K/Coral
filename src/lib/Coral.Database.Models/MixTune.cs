namespace Coral.Database.Models;

/// <summary>One line of a tracklist. It ends where the next one starts. No artist and title: "ID - ID".</summary>
public class MixTune : BaseTable
{
    public Guid MixTracklistId { get; set; }
    public MixTracklist MixTracklist { get; set; } = null!;

    public int Order { get; set; }
    public int StartSeconds { get; set; }

    /// <summary>The library's track. Null when it is known by name only, or the track is gone.</summary>
    public Guid? TrackId { get; set; }
    public Track? Track { get; set; }

    /// <summary>Also kept for a library track, so the line keeps its name when the track goes.</summary>
    public string? Artist { get; set; }
    public string? Title { get; set; }

    /// <summary>Coral isn't sure.</summary>
    public bool Maybe { get; set; }

    /// <summary>Played over the tune before it ("w/").</summary>
    public bool Over { get; set; }

    /// <summary>The user set this line: Coral never changes it.</summary>
    public bool ByUser { get; set; }

    public List<MixTuneMatch> Matches { get; set; } = [];

    public bool HasName => !string.IsNullOrEmpty(Title);
}

/// <summary>A track a line can be, best first.</summary>
public class MixTuneMatch
{
    public Guid MixTuneId { get; set; }
    public int Position { get; set; }
    public Guid TrackId { get; set; }
    public Track Track { get; set; } = null!;
}
