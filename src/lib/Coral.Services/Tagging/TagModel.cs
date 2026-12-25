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
public record FilePicture(int Type, string Mime, string Description, byte[] Data, int Width = 0, int Height = 0);

/// <summary>Everything the tag editor reads from a file.</summary>
public record FileTags(IReadOnlyList<TagEntry> Tags, IReadOnlyList<AppDataEntry> AppData, IReadOnlyList<FilePicture> Pictures)
{
    /// <summary>The value of a tag, or null when the file has none.</summary>
    public string? this[string key] => Tags.FirstOrDefault(t => t.Key == key)?.Value;
}

/// <summary>
/// What a save changes in one file. A tag set to null is removed; a tag that isn't named stays as it is.
/// </summary>
/// <param name="Cover">A new or removed cover; null leaves the file's pictures as they are.</param>
public record TagChanges(IReadOnlyDictionary<string, string?> Tags, CoverChange? Cover = null);

/// <summary>A file's new front cover, or none.</summary>
public record CoverChange(FilePicture? Picture);

/// <summary>Which of a file's pictures is its cover: the front covers, else the first picture of type "other".</summary>
internal static class CoverPlace
{
    private const int Other = 0, Front = 3;

    /// <summary>The items (blocks, frames, lines) with the new cover in the cover's place, or at the end; null removes it.</summary>
    /// <param name="typeOf">An item's picture type, null for one that is no picture.</param>
    public static List<T> Put<T>(IReadOnlyList<T> items, Func<T, int?> typeOf, T? cover) where T : class
    {
        var places = Of(items, typeOf);
        var result = items.Where((_, i) => !places.Contains(i)).ToList();
        if (cover != null)
            result.Insert(places.Count > 0 ? places[0] : result.Count, cover);
        return result;
    }

    /// <summary>The cover of these pictures, or null.</summary>
    public static FilePicture? In(IReadOnlyList<FilePicture> pictures) => Of(pictures, p => p.Type) is [var first, ..] ? pictures[first] : null;

    private static List<int> Of<T>(IReadOnlyList<T> items, Func<T, int?> typeOf)
    {
        var types = items.Select(typeOf).ToList();
        var fronts = Enumerable.Range(0, types.Count).Where(i => types[i] == Front).ToList();
        return fronts.Count > 0 ? fronts : types.IndexOf(Other) is >= 0 and var other ? [other] : [];
    }
}
