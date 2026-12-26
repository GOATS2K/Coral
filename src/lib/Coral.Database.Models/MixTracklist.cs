namespace Coral.Database.Models;

public enum MixState
{
    /// <summary>A user hid the offer or took the track out of Mixes. Lines it had stay stored.</summary>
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
    /// <summary>A user said this track is a mix. It has no tracklist yet: Coral offers one.</summary>
    Marked,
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

    /// <summary>What Coral does with the mix, and whether the track is in Mixes. Never touches the lines.</summary>
    public MixState State { get; set; }

    /// <summary>A user changed the lines. A new search keeps the ones the user set (<see cref="MixTune.ByUser"/>).</summary>
    public bool Edited { get; set; }

    /// <summary>Goes up when the lines change, the tracklist is removed or the track is taken out of Mixes. A save must name the one it saw.</summary>
    public int Revision { get; set; }

    public List<MixTune> Tunes { get; set; } = [];
}
