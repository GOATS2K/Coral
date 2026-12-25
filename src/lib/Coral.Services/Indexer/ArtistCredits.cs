using System.Text.RegularExpressions;
using Coral.Database.Models;
using Coral.Services.Helpers;

namespace Coral.Services.Indexer;

/// <summary>One artist credited on a track, as parsed from its tags.</summary>
public record ArtistCredit(string Name, ArtistRole Role);

/// <summary>Reads the credits of a track from its artist tag and title.</summary>
public static partial class ArtistCredits
{
    private const string UnknownArtist = "Unknown Artist";
    private static readonly Regex RemixerParsingRegex = RegexPatterns.RemixerParsing();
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

        // "A feat. B" in the artist tag: A is the main artist, B a guest
        var (main, tagGuests) = SplitFeaturing(artistTag ?? string.Empty, rules);
        credits.AddRange(Split(main, rules).Select(name => new ArtistCredit(name, ArtistRole.Main)));
        if (tagGuests.Length > 0)
            credits.AddRange(Split(tagGuests, rules).Select(name => new ArtistCredit(name, ArtistRole.Guest)));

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

        // A name credited as main and as guest is main
        var result = new List<ArtistCredit>();
        foreach (var credit in credits)
        {
            if (!result.Contains(credit) && !(credit.Role == ArtistRole.Guest && result.Any(c => c.Name == credit.Name && c.Role == ArtistRole.Main)))
                result.Add(credit);
        }
        return result;
    }

    /// <summary>
    /// An artist tag in its main part and its guests: "A &amp; B feat. C" gives "A &amp; B" and "C". A never-split
    /// name that holds "feat." stays whole.
    /// </summary>
    private static (string Main, string Guests) SplitFeaturing(string artistTag, ArtistNameRules rules)
    {
        foreach (Match match in FeaturingInText().Matches(artistTag))
        {
            if (InsideNeverSplit(artistTag, match.Index, rules))
                continue;
            return (artistTag[..match.Index].Trim(), artistTag[(match.Index + match.Length)..].Trim());
        }
        return (artistTag, string.Empty);
    }

    private static bool InsideNeverSplit(string text, int index, ArtistNameRules rules)
    {
        foreach (var name in rules.NeverSplit)
        {
            for (var at = FindWhole(text, name); at >= 0; at = at + 1 < text.Length ? FindWhole(text, name, at + 1) : -1)
            {
                if (index >= at && index < at + name.Length)
                    return true;
            }
        }
        return false;
    }

    // " feat. ", " ft. " (with the dot) or " featuring ": words that only hold "feat" or "ft" (Defeated, Left) don't count
    [GeneratedRegex(@"\s+(?:feat\.|ft\.|featuring)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex FeaturingInText();

    // "(feat. X)", "[ft X]", "(featuring X)": the dot may be left out inside brackets, as before
    [GeneratedRegex(@"[(\[](?:feat|ft|featuring)\.?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex FeaturingInBrackets();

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
    internal static string MainPart(string artistTag) => SplitFeaturing(artistTag, ArtistNameRules.None).Main.Trim();

    /// <summary>The names a part of a tag is credited as: split by the separators, then the rules applied.</summary>
    internal static List<string> SplitNames(string artists, ArtistNameRules? rules = null) =>
        Split(artists, rules ?? ArtistNameRules.None).ToList();

    private static string? ParseRemixers(string title)
    {
        // supports both (artist remix) and [artist remix]
        var remixerMatch = RemixerParsingRegex.Match(title).Groups.Values.Where(a => !string.IsNullOrEmpty(a.Value));
        return remixerMatch.LastOrDefault()?.Value.Trim();
    }

    /// <summary>
    /// The guests a title names: "(feat. X)", "[feat. X]", or "feat. X" without brackets, which ends where a bracket
    /// starts ("Song feat. X (Y Remix)": X). Brackets inside a guest's name stay ("(feat. X (UK))": "X (UK)").
    /// </summary>
    internal static string? ParseFeaturingArtists(string title)
    {
        var bracketed = FeaturingInBrackets().Match(title);
        var bare = FeaturingInText().Match(title);
        if (bracketed.Success && (!bare.Success || bracketed.Index < bare.Index))
        {
            var start = bracketed.Index + bracketed.Length;
            var depth = 1;
            for (var i = start; i < title.Length; i++)
            {
                if (title[i] is '(' or '[')
                    depth++;
                else if (title[i] is ')' or ']' && --depth == 0)
                    return title[start..i].Trim();
            }
            return title[start..].Trim();
        }
        if (bare.Success)
        {
            var start = bare.Index + bare.Length;
            var end = title.IndexOfAny(['(', '['], start);
            return (end < 0 ? title[start..] : title[start..end]).Trim();
        }
        return null;
    }
}
