using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>Turns a genre tag into the genres it lists.</summary>
public static class GenreNames
{
    // ATL joins a tag's separate values with ';' (Settings.DisplayValueSeparator); people write the rest by hand
    private static readonly char[] Separators = [';', '/', ','];

    /// <summary>
    /// "Drum & Bass, 140 / Deep Dubstep" gives ["Drum & Bass", "140", "Deep Dubstep"]: split on ; / and comma,
    /// trimmed, empty values and repeats dropped, in the order the tag lists them.
    /// </summary>
    public static List<string> Split(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return [];

        return TextSanitizer.SanitizeForUtf8(tag)!
            .Split(Separators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }
}
