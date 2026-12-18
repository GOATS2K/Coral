namespace Coral.Database.Models;

public enum MusicalKeySource
{
    /// <summary>From the file's key tag (written by a DJ tool such as Serato, Rekordbox or Mixed In Key).</summary>
    Tag,

    /// <summary>Estimated by Coral when the track was analysed.</summary>
    Estimated,
}
