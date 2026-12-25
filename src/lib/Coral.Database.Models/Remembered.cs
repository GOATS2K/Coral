namespace Coral.Database.Models;

/// <summary>
/// A track that left Coral with its music folder, or because its file is gone (TrackMemory). Its id is the track's: the
/// same file gets the track back with it, and playlists keep their rows by it meanwhile.
/// </summary>
public class RememberedTrack : BaseTable
{
    public string FilePath { get; set; } = null!;
    public decimal FileSizeInBytes { get; set; }
    public DateTime FileWrittenAt { get; set; }
    public int DurationInSeconds { get; set; }

    /// <summary>The file's own tags, never a value saved only in Coral. Null when not known.</summary>
    public string? FileTitle { get; set; }
    public string? FileArtist { get; set; }

    /// <summary>What a playlist's greyed row shows.</summary>
    public string Title { get; set; } = null!;
    public string Artist { get; set; } = null!;

    /// <summary>The file alone is gone: its own directory still has music.</summary>
    public bool FileGone { get; set; }

    /// <summary>Key, BPM and mood, the plays, and who hid it from recommendations, as JSON (TrackMemory).</summary>
    public string Analysis { get; set; } = null!;
    public string Plays { get; set; } = null!;
    public string HiddenBy { get; set; } = null!;
}

/// <summary>A <see cref="TagOverride"/> of a <see cref="RememberedTrack"/>.</summary>
public class RememberedTagOverride : BaseTable
{
    public Guid TrackId { get; set; }
    public string Key { get; set; } = null!;
    public string? Value { get; set; }
    public string? FileValue { get; set; }
    public bool WritePending { get; set; }
}

/// <summary>An album that left with the last of its tracks. It gets its id, added date and favourites back.</summary>
public class RememberedAlbum : BaseTable
{
    public string Name { get; set; } = null!;
    public int? ReleaseYear { get; set; }
    public int? DiscTotal { get; set; }
    public int? TrackTotal { get; set; }
    public string? GroupKey { get; set; }
    /// <summary>The tracks that left with it: the album most of them return to is this one.</summary>
    public List<Guid> TrackIds { get; set; } = [];
    /// <summary>Whose favourite it was, as JSON (TrackMemory).</summary>
    public string FavoritedBy { get; set; } = null!;
}

/// <summary>An artist that left with the last of their tracks, found again by name.</summary>
public class RememberedArtist : BaseTable
{
    public string Name { get; set; } = null!;
    public string FavoritedBy { get; set; } = null!;
}
