using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Coral.Services.Tagging;

/// <summary>How the values a template reads out of names are cased.</summary>
public enum TagCase { Keep, Title, Sentence, Lower, Upper }

/// <summary>Plain text to find, in any casing, and what replaces it.</summary>
public record TextSwap(string Find, string Replace);

/// <summary>What runs on a file name before a template reads it: find and replace, then the casing.</summary>
public record NameCleanup(IReadOnlyList<TextSwap> Swaps, TagCase Case)
{
    public static readonly NameCleanup None = new([], TagCase.Keep);
}

/// <summary>A file's tags for a template, and its name.</summary>
/// <param name="Tags">By Coral's key ("album_artist", "date", "mood").</param>
/// <param name="FileName">The file's name with its extension ("01 - Title.flac").</param>
public record TemplateFile(IReadOnlyDictionary<string, string> Tags, string FileName);

/// <summary>
/// Templates with curly braces that read tags out of a file name ("{track} - {artist} - {title}"), for Fill from
/// filename in Coral.Desktop. Coral.Web's tagPattern.ts does the same: both are tested on
/// tests/Content/tagging/templates.json.
/// </summary>
public static partial class TagTemplate
{
    [GeneratedRegex(@"\d{4}")]
    private static partial Regex FourDigits();

    // MARK: Tags from names

    /// <summary>The tag names a template reads, in capitals, and each value; values are null when the name doesn't fit.</summary>
    public record ReadResult(IReadOnlyList<string> Names, IReadOnlyList<string>? Values);

    /// <summary>Tags out of a file name: the template's {tags} are the parts between its text.</summary>
    public static ReadResult Read(string template, TemplateFile file, NameCleanup cleanup)
    {
        var names = new List<string>();
        var pattern = new StringBuilder("^");
        foreach (var part in Regex.Split(template, @"(\{[^{}]+\})"))
        {
            if (part.Length > 2 && part[0] == '{' && part[^1] == '}' && !part[1..^1].Contains('{'))
            {
                names.Add(part[1..^1].ToUpperInvariant());
                pattern.Append("(.+?)");
            }
            else
                pattern.Append(Regex.Escape(part));
        }
        pattern.Append('$');
        var stem = Swap(Path.GetFileNameWithoutExtension(file.FileName), cleanup.Swaps);
        var m = Regex.Match(stem, pattern.ToString());
        if (!m.Success)
            return new ReadResult(names, null);
        var values = names.Select((name, i) =>
        {
            var key = TagKeys.Normalize(name);
            var value = m.Groups[i + 1].Value.Trim();
            if (HasCase(key))
                value = ApplyCase(value, cleanup.Case);
            return KeepDate(file, key, WithoutZeros(key, value));
        }).ToList();
        return new ReadResult(names, values);
    }

    /// <summary>Names start numbers with a zero to sort well; the tag is the plain number: "01" is 1. "A1" stays.</summary>
    private static string WithoutZeros(string key, string value) =>
        key is TagKeys.Track or TagKeys.TrackTotal or TagKeys.Disc or TagKeys.DiscTotal && value.Length > 1 && value.All(char.IsAsciiDigit)
            ? value[..^1].TrimStart('0') + value[^1..]
            : value;

    /// <summary>A year read from a name keeps the file's full date when it is the same year: 2021 never cuts "2021-05-14".</summary>
    private static string KeepDate(TemplateFile file, string key, string value)
    {
        var date = file.Tags.GetValueOrDefault(TagKeys.Date) ?? "";
        return key == TagKeys.Date && value.Length == 4 && value.All(char.IsAsciiDigit) && FourDigits().Match(date).Value == value ? date : value;
    }

    /// <summary>Replaces plain text, in any casing. Spaces left double or at the ends go.</summary>
    public static string Swap(string text, IReadOnlyList<TextSwap> swaps)
    {
        var used = swaps.Where(s => s.Find.Length > 0).ToList();
        if (used.Count == 0)
            return text;
        foreach (var swap in used)
            text = Regex.Replace(text, Regex.Escape(swap.Find), _ => swap.Replace, RegexOptions.IgnoreCase);
        return Regex.Replace(text, " {2,}", " ").Trim();
    }

    // MARK: Casing

    private static readonly Regex AlwaysUpper = new(@"^(vip|dj|mc|ep|lp|uk|usa|ii|iii|iv)$", RegexOptions.IgnoreCase);
    private static readonly Regex AlwaysLower = new(@"^(x|feat|ft|vs|v\d+)$", RegexOptions.IgnoreCase);

    /// <summary>Capitals inside a word are on purpose: VIP, McCartney, dBridge.</summary>
    private static readonly Regex Deliberate = new(@"\p{L}\p{Lu}");

    private static readonly Regex Word = new(@"[\p{L}\p{N}][\p{L}\p{N}'’]*");

    /// <summary>Codes keep their casing.</summary>
    public static bool HasCase(string key) => key is not (TagKeys.CatalogNumber or TagKeys.Isrc or TagKeys.Upc or TagKeys.Key);

    public static string ApplyCase(string text, TagCase to)
    {
        switch (to)
        {
            case TagCase.Keep:
                return text;
            case TagCase.Lower:
                return text.ToLowerInvariant();
            case TagCase.Upper:
                return text.ToUpperInvariant();
        }
        // All in capitals: they say nothing about single words
        var shouting = Regex.IsMatch(text, @"\p{Lu}.*\s.*\p{Lu}") && !Regex.IsMatch(text, @"\p{Ll}");
        var first = true;
        return Word.Replace(shouting ? text.ToLowerInvariant() : text, m =>
        {
            var capital = to == TagCase.Title || first;
            first = false;
            return CaseWord(m.Value, capital);
        });
    }

    private static string CaseWord(string w, bool capital)
    {
        if (AlwaysUpper.IsMatch(w))
            return w.ToUpperInvariant();
        if (AlwaysLower.IsMatch(w))
            return w.ToLowerInvariant();
        if (Deliberate.IsMatch(w))
            return w;
        return capital ? char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant() : w.ToLowerInvariant();
    }
}
