namespace Coral.Services.Tagging;

/// <summary>
/// The common tags Coral has no field for, by one name, and their names in ID3. Convert takes them from one type of file
/// to another with it, so a FLAC's COMPOSER is an MP3's TCOM. Vorbis comments and M4A use the shared name, or the atom
/// <see cref="Mp4Naming"/> gives it. Only for Convert: the tag editor's keys stay, as Coral-only values are kept by them.
/// </summary>
internal static class SharedTagNames
{
    private const string Lyrics = "lyrics";

    /// <param name="V23">The frame in ID3v2.3, as the editor's key. Null: a TXXX frame.</param>
    /// <param name="V24">The frame in ID3v2.4.</param>
    /// <param name="Also">Other names of the same tag: ID3v2.2's frame, M4A's atom, names other apps use.</param>
    private sealed record Shared(string Name, string? V23, string? V24, params string[] Also);

    private static readonly Shared[] All =
    [
        new("composer", "tcom", "tcom", "tcm"),
        new("remixer", "tpe4", "tpe4", "tp4", "remixed by", "mixartist"),
        new("lyricist", "text", "text", "txt"),
        new("conductor", "tpe3", "tpe3", "tp3"),
        new("copyright", "tcop", "tcop", "tcr"),
        new(Lyrics, Id3Naming.Lyrics, Id3Naming.Lyrics, "unsyncedlyrics"),
        new("grouping", "tit1", "tit1", "tt1"),
        new("subtitle", "tit3", "tit3", "tt3"),
        new("originalartist", "tope", "tope", "toa"),
        new("originaldate", "tory", "tdor", "tor"),
        new("encodedby", "tenc", "tenc", "ten"),
        new("media", "tmed", "tmed", "tmt"),
        new("language", "tlan", "tlan", "tla"),
        new("mood", null, "tmoo"),
        new("titlesort", "tsot", "tsot", "tst", "sonm"),
        new("artistsort", "tsop", "tsop", "tsp", "soar"),
        new("albumsort", "tsoa", "tsoa", "tsa", "soal"),
        new("albumartistsort", "tso2", "tso2", "ts2", "soaa"),
        // As the scan reads it (ReleaseTags): LABEL, then ORGANIZATION, then PUBLISHER
        new(TagKeys.Label, TagKeys.Label, TagKeys.Label, "organization", "publisher"),
    ];

    /// <summary>What only says how the old file was made.</summary>
    private static readonly string[] OfTheOldFile = ["tsse", "tss", "tlen", "tle", "tsiz", "tsi", "encoder"];

    /// <summary>A file's tags by the shared names. A second tag with the same meaning keeps its own name.</summary>
    /// <param name="appData">Lyrics are among it for ID3, and Serato's text for FLAC and Ogg.</param>
    public static Dictionary<string, string> Read(IReadOnlyDictionary<string, string> tags, IReadOnlyList<AppDataEntry> appData)
    {
        var result = tags.Where(t => t.Key != TagKeys.Cover && !OfTheOldFile.Contains(t.Key) && !string.IsNullOrWhiteSpace(t.Value))
            .ToDictionary(t => t.Key, t => t.Value);
        if (appData.Select(Mp3File.LyricsOf).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) is { } lyrics)
            result.TryAdd(Lyrics, lyrics);
        foreach (var text in appData.Select(VorbisComments.TextOf).OfType<NativeEntry>())
            result.TryAdd(text.Name.ToLowerInvariant(), text.Value);
        foreach (var tag in All.Where(t => !result.ContainsKey(t.Name)))
        {
            if (new[] { tag.V23, tag.V24 }.Concat(tag.Also).FirstOrDefault(n => n != null && result.ContainsKey(n)) is { } name && result.Remove(name, out var value))
                result[tag.Name] = value;
        }
        return result;
    }

    /// <summary>The shared names as the keys to write in a new file.</summary>
    /// <param name="id3">2.3 or 2.4 as 3 or 4; null for FLAC and M4A.</param>
    public static Dictionary<string, string> For(IReadOnlyDictionary<string, string> tags, int? id3)
    {
        var result = new Dictionary<string, string>();
        foreach (var (name, value) in tags)
        {
            var shared = All.FirstOrDefault(t => t.Name == name);
            // An ID3 description can have characters a Vorbis comment's name can't
            var key = id3 == null ? string.Concat(name.Select(c => c is >= ' ' and <= '~' and not '=' ? c : '_')) : (id3 == 4 ? shared?.V24 : shared?.V23) ?? name;
            result.TryAdd(key, value);
        }
        return result;
    }
}
