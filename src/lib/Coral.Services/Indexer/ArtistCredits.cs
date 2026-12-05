using System.Text.RegularExpressions;
using Coral.Database.Models;
using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>One artist credited on a track, as parsed from its tags.</summary>
public record ArtistCredit(string Name, ArtistRole Role);

/// <summary>Reads the credits of a track from its artist tag and title.</summary>
public static class ArtistCredits
{
    private const string UnknownArtist = "Unknown Artist";
    private static readonly Regex RemixerParsingRegex = RegexPatterns.RemixerParsing();
    private static readonly Regex FeaturingArtistParsingRegex = RegexPatterns.FeaturingArtistParsing();
    private static readonly string[] SplitSeparators = [",", "&", ";", " x ", " feat. ", " ft. ", " Feat. ", " Ft. "];

    /// <summary>
    /// The credits in the order they appear: the artist tag left to right ("Pola &amp; Bryson": Pola, Bryson, both
    /// Main), then artists featured in the title (Guest), then remixers in the title (Remixer). Each name and
    /// role once. A missing artist tag gives "Unknown Artist". With <paramref name="rules"/>, never-split names
    /// stay whole and merged spellings are credited as the kept artist.
    /// </summary>
    public static List<ArtistCredit> Parse(string? artistTag, string? title, ArtistNameRules? rules = null)
    {
        title ??= string.Empty;
        rules ??= ArtistNameRules.None;
        var credits = new List<ArtistCredit>();
        credits.AddRange(Split(artistTag ?? string.Empty, rules).Select(name => new ArtistCredit(name, ArtistRole.Main)));

        var featuring = ParseFeaturingArtists(title);
        if (!string.IsNullOrEmpty(featuring))
        {
            credits.AddRange(Split(featuring, rules).Select(name => new ArtistCredit(name, ArtistRole.Guest)));
        }

        var remixers = ParseRemixers(title);
        if (!string.IsNullOrEmpty(remixers))
        {
            credits.AddRange(Split(remixers, rules).Select(name => new ArtistCredit(name, ArtistRole.Remixer)));
        }

        return credits.Distinct().ToList();
    }

    private static IEnumerable<string> Split(string artists, ArtistNameRules rules)
    {
        // Never-split names become placeholders first, so their separators don't split them
        var whole = new List<string>();
        foreach (var name in rules.NeverSplit)
        {
            var start = 0;
            while (start < artists.Length && FindWhole(artists, name, start) is var index and >= 0)
            {
                var placeholder = $"\u0001{whole.Count}\u0001";
                whole.Add(name);
                artists = string.Concat(artists.AsSpan(0, index), placeholder, artists.AsSpan(index + name.Length));
                start = index + placeholder.Length;
            }
        }

        return artists
            .Split(SplitSeparators, StringSplitOptions.TrimEntries)
            .Select(name => name.Length > 2 && name[0] == '\u0001' && name[^1] == '\u0001'
                ? whole[int.Parse(name[1..^1])]
                : name)
            .Select(name => TextSanitizer.SanitizeForUtf8(string.IsNullOrEmpty(name) ? UnknownArtist : rules.Resolve(name))!)
            .Distinct();
    }

    /// <summary>
    /// Where <paramref name="name"/> stands as a whole credit in <paramref name="artists"/> (between separators or
    /// the ends, ignoring case), from <paramref name="start"/>; -1 when it doesn't.
    /// </summary>
    internal static int FindWhole(string artists, string name, int start = 0)
    {
        for (var index = artists.IndexOf(name, start, StringComparison.OrdinalIgnoreCase);
             index >= 0;
             index = index + 1 < artists.Length ? artists.IndexOf(name, index + 1, StringComparison.OrdinalIgnoreCase) : -1)
        {
            var before = artists[..index].TrimEnd();
            var after = artists[(index + name.Length)..].TrimStart();
            if ((before.Length == 0 || SplitSeparators.Any(s => before.EndsWith(s.TrimEnd(), StringComparison.Ordinal)))
                && (after.Length == 0 || SplitSeparators.Any(s => after.StartsWith(s.TrimStart(), StringComparison.Ordinal))))
                return index;
        }

        return -1;
    }

    /// <summary>
    /// The part of an artist tag before any "feat." credit: "Pola &amp; Bryson feat. X" gives "Pola &amp; Bryson".
    /// </summary>
    internal static string MainPart(string artistTag)
    {
        var cut = artistTag.Length;
        foreach (var separator in FeaturingSeparators)
        {
            var index = artistTag.IndexOf(separator, StringComparison.OrdinalIgnoreCase);
            if (index >= 0 && index < cut)
                cut = index;
        }

        return artistTag[..cut].Trim();
    }

    private static readonly string[] FeaturingSeparators = [" feat. ", " ft. "];

    /// <summary>The names a part of a tag is credited as: split by the separators, then the rules applied.</summary>
    internal static List<string> SplitNames(string artists, ArtistNameRules? rules = null) =>
        Split(artists, rules ?? ArtistNameRules.None).ToList();

    private static string? ParseRemixers(string title)
    {
        // supports both (artist remix) and [artist remix]
        var remixerMatch = RemixerParsingRegex.Match(title).Groups.Values.Where(a => !string.IsNullOrEmpty(a.Value));
        return remixerMatch.LastOrDefault()?.Value.Trim();
    }

    private static string? ParseFeaturingArtists(string title)
    {
        var featuringMatch = FeaturingArtistParsingRegex.Match(title);
        return featuringMatch.Groups.Values.LastOrDefault()?.Value.Trim();
    }
}
