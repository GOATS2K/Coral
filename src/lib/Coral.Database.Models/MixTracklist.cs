namespace Coral.Database.Models;

public enum MixState
{
    /// <summary>A user hid the offer: this track is no mix. It has no lines.</summary>
    NotAMix,
    /// <summary>Waits until every track in the library has a fingerprint.</summary>
    Learning,
    /// <summary>Waits for another mix.</summary>
    Waiting,
    Searching,
    Ready,
    /// <summary>The mix's file couldn't be read.</summary>
    Failed,
    /// <summary>The search ended with a fault of Coral's own. The file may be fine.</summary>
    SearchFailed,
    /// <summary>A user removed the tracklist. Its lines stay stored, for Undo and for making it again.</summary>
    Removed,
}

/// <summary>
/// A mix's tracklist: which tune plays when. One per mix, for every user. It belongs to the file: a moved file is a new
/// track, so the tracklist outlives its track and finds the new one after a scan (<see cref="FileSizeInBytes"/>,
/// <see cref="DurationInSeconds"/>, <see cref="FileName"/>).
/// </summary>
public class MixTracklist : BaseTable
{
    /// <summary>Null while the file is gone.</summary>
    public Guid? TrackId { get; set; }
    public Track? Track { get; set; }

    public decimal FileSizeInBytes { get; set; }
    public int DurationInSeconds { get; set; }
    public string FileName { get; set; } = "";

    /// <summary>What Coral does with the mix. Never touches the lines, and never raises <see cref="Revision"/>.</summary>
    public MixState State { get; set; }

    /// <summary>A user changed the lines: a search then only names free "ID - ID" lines.</summary>
    public bool Edited { get; set; }

    /// <summary>Goes up when the lines change or the tracklist is removed. A save must name the one it saw.</summary>
    public int Revision { get; set; }

    public List<MixTune> Tunes { get; set; } = [];
}
