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
/// Templates with curly braces ("{track} - {artist} - {title}") that read tags out of a file name, and write a name from
/// tags: Fill from filename and Tag to filename in Coral.Desktop. Coral.Web's tagPattern.ts does the same: both are tested on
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

    // MARK: Names from tags

    /// <summary>A file's new name.</summary>
    /// <param name="Folder">Inside the music folder ("Artist/2020 - Album"); null: the template has no folder.</param>
    /// <param name="Stem">Without the file type; it can be empty.</param>
    /// <param name="Empty">The keys the template needs and the file has no value for, or only dots: such a file keeps its name.</param>
    public record WriteResult(string? Folder, string Stem, string Name, IReadOnlyList<string> Empty);

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex TagInBraces();

    /// <summary>What a file name can't hold on Windows, macOS or Linux. Each becomes "-".</summary>
    [GeneratedRegex(@"[\\/:*?""<>|\x00-\x1f]")]
    private static partial Regex BadCharacter();

    /// <summary>What is wrong with a template for file names, whatever the file.</summary>
    public static string? WriteError(string template)
    {
        var rest = TagInBraces().Replace(template, "");
        if (rest.Contains('{'))
            return "A { has no }.";
        if (rest.Contains('}'))
            return "A } has no {.";
        if (TagInBraces().Matches(template).Any(m => string.IsNullOrWhiteSpace(m.Groups[1].Value)))
            return "A {} has no tag name.";
        return Parts(template).SkipLast(1).Any(part => !part.Contains('{') && Clean(part).Length == 0) ? "The template gives no folder name." : null;
    }

    /// <summary>The folders of a template and its file name: / and \ both start a new one. In a tag they are "-".</summary>
    private static string[] Parts(string template) => template.Split('/', '\\');

    /// <summary>A template with folders is for names only: a file's name has none to read.</summary>
    public static bool HasFolder(string template) => Parts(template).Length > 1;

    private static string Clean(string name) => BadCharacter().Replace(name, "-").Trim().TrimEnd('.', ' ');

    /// <summary>A file's new name, and folder, from its tags. It keeps its file type.</summary>
    public static WriteResult Write(string template, TemplateFile file)
    {
        var empty = new List<string>();
        var parts = Parts(template).Select(part =>
        {
            var used = new List<string>();
            var name = Clean(TagInBraces().Replace(part, m =>
            {
                var tag = m.Groups[1].Value.Trim();
                var value = NameValue(file, tag);
                used.Add(TagKeys.Normalize(tag));
                if (value.Length == 0)
                    empty.Add(used[^1]);
                return value;
            }));
            // Only dots: no name at all
            if (name.Length == 0)
                empty.AddRange(used);
            return name;
        }).ToList();
        return new WriteResult(parts.Count == 1 ? null : string.Join('/', parts.SkipLast(1)), parts[^1], parts[^1] + Path.GetExtension(file.FileName),
            empty.Distinct().ToList());
    }

    /// <summary>A tag's value in a file name: a track number has two digits, a year is the four digits of the date.</summary>
    private static string NameValue(TemplateFile file, string name)
    {
        var key = TagKeys.Normalize(name);
        var value = (file.Tags.GetValueOrDefault(key) ?? "").Trim();
        if (key is TagKeys.Track or TagKeys.Disc)
            value = value.Split('/')[0].Trim();
        if (key == TagKeys.Track && value.Length == 1 && char.IsAsciiDigit(value[0]))
            return "0" + value;
        return name.Equals("year", StringComparison.OrdinalIgnoreCase) ? FourDigits().Match(value).Value : value;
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
