namespace Coral.Services.Tagging;

/// <summary>
/// One tag of a file as the editor shows it: Coral's key ("title", "album_artist", or a lower-case name). Count: how
/// many different values the file stores for it (several ARTIST lines, or TPUB and TXXX:LABEL); Value joins them.
/// </summary>
public record TagEntry(string Key, string Value, int Count = 1);

/// <summary>
/// Data another app keeps in a file (Serato's cue points, an ID3 PRIV frame): shown read-only, never changed.
/// </summary>
/// <param name="Name">The name in the file ("SERATO_MARKERS_V2", "GEOB:Serato Markers2").</param>
/// <param name="Data">The bytes as stored, for the byte-for-byte check.</param>
public record AppDataEntry(string Name, byte[] Data);

/// <summary>A picture in a file. Type is the ID3/FLAC picture type: 3 is the front cover, 0 "other".</summary>
public record FilePicture(int Type, string Mime, string Description, byte[] Data);

/// <summary>Everything the tag editor reads from a file.</summary>
public record FileTags(IReadOnlyList<TagEntry> Tags, IReadOnlyList<AppDataEntry> AppData, IReadOnlyList<FilePicture> Pictures)
{
    /// <summary>The value of a tag, or null when the file has none.</summary>
    public string? this[string key] => Tags.FirstOrDefault(t => t.Key == key)?.Value;
}

/// <summary>A new front cover: the picture's bytes, MIME type and size.</summary>
public record NewPicture(byte[] Data, string Mime, int Width, int Height);

/// <summary>
/// What a save changes in one file. A tag set to null is removed; a tag that isn't named stays as it is.
/// Cover: null keeps the pictures, <see cref="CoverChange.Remove"/> removes the front cover, a picture replaces it.
/// </summary>
public record TagChanges(IReadOnlyDictionary<string, string?> Tags, CoverChange? Cover = null)
{
    public static TagChanges Of(IReadOnlyDictionary<string, string?> tags) => new(tags);
    public bool IsEmpty => Tags.Count == 0 && Cover == null;
}

/// <summary>A new front cover, or none (<see cref="Remove"/>).</summary>
public record CoverChange(NewPicture? Picture)
{
    public static readonly CoverChange Remove = new((NewPicture?)null);
}
