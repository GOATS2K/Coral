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
    /// role once. A missing artist tag gives "Unknown Artist".
    /// </summary>
    public static List<ArtistCredit> Parse(string? artistTag, string? title)
    {
        title ??= string.Empty;
        var credits = new List<ArtistCredit>();
        credits.AddRange(Split(artistTag ?? string.Empty).Select(name => new ArtistCredit(name, ArtistRole.Main)));

        var featuring = ParseFeaturingArtists(title);
        if (!string.IsNullOrEmpty(featuring))
        {
            credits.AddRange(Split(featuring).Select(name => new ArtistCredit(name, ArtistRole.Guest)));
        }

        var remixers = ParseRemixers(title);
        if (!string.IsNullOrEmpty(remixers))
        {
            credits.AddRange(Split(remixers).Select(name => new ArtistCredit(name, ArtistRole.Remixer)));
        }

        return credits.Distinct().ToList();
    }

    private static IEnumerable<string> Split(string artists) => artists
        .Split(SplitSeparators, StringSplitOptions.TrimEntries)
        .Select(name => TextSanitizer.SanitizeForUtf8(string.IsNullOrEmpty(name) ? UnknownArtist : name)!)
        .Distinct();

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
