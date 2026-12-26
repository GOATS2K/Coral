namespace Coral.Services.Tagging;

/// <summary>
/// The keys of the tags Coral has a field for, as the editor and the API name them. Any other tag goes by its own
/// name in lower case ("mood", "tcom").
/// </summary>
public static class TagKeys
{
    public const string Title = "title";
    public const string Artist = "artist";
    public const string Album = "album";
    public const string AlbumArtist = "album_artist";
    public const string Date = "date";
    public const string Genre = "genre";
    public const string Label = "label";
    public const string CatalogNumber = "catalognumber";
    public const string Track = "track";
    public const string TrackTotal = "tracktotal";
    public const string Disc = "disc";
    public const string DiscTotal = "disctotal";
    public const string Key = "initialkey";
    public const string Bpm = "bpm";
    public const string Isrc = "isrc";
    public const string Upc = "upc";
    public const string Compilation = "compilation";
    public const string Comment = "comment";

    /// <summary>
    /// The album's cover, Coral's own key and never a tag. In a file: the hash of its cover picture. In a row: see
    /// <see cref="CoverRows"/>.
    /// </summary>
    public const string Cover = "_cover";

    /// <summary>Every key Coral has a field for, in the editor's order.</summary>
    public static readonly string[] Known =
    [
        Title, Artist, Album, AlbumArtist, Date, Genre, Label, CatalogNumber, Track, TrackTotal, Disc, DiscTotal,
        Key, Bpm, Isrc, Upc, Compilation, Comment,
    ];

    /// <summary>Names people write in templates for a key that has another name here.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["albumartist"] = AlbumArtist,
        ["year"] = Date,
        ["tracknumber"] = Track,
        ["discnumber"] = Disc,
        ["key"] = Key,
    };

    /// <summary>The key for a name as people write it: "ALBUMARTIST" is album_artist, "Mood" is mood.</summary>
    public static string Normalize(string name)
    {
        var trimmed = name.Trim();
        return Aliases.TryGetValue(trimmed, out var key) ? key : trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Whether a request may name a tag so: printable ASCII, no "=", and not starting with "_" (kept for Coral's own keys).
    /// </summary>
    public static bool IsValidName(string name) =>
        name.Length is > 0 and <= 64 && name[0] != '_' && name.Trim().Length == name.Length
        && name.All(c => c is >= ' ' and <= '~' and not '=');
}
