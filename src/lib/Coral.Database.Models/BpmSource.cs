namespace Coral.Database.Models;

public enum BpmSource
{
    /// <summary>From the file's BPM tag (written by a DJ tool such as Serato, Rekordbox or Mixed In Key).</summary>
    Tag,

    /// <summary>Estimated by Coral when the track was analysed.</summary>
    Estimated,
}
