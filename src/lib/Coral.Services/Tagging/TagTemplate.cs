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
/// tags: Fill from filename, Tag to filename and Convert in Coral.Desktop. A "?" makes a tag optional, and the text after it
/// belongs to it: "{track? - }" is "01 - ", or nothing without a track number. Coral.Web's tagPattern.ts does the same: both are tested on
/// tests/Content/tagging/templates.json.
/// </summary>
public static partial class TagTemplate
{
    /// <summary>A tag in a template: its name, and with a "?" the text that goes with it.</summary>
    [GeneratedRegex(@"\{(?<name>[^{}?]*)(\?(?<text>[^{}]*))?\}")]
    private static partial Regex TagInBraces();

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex FourDigits();

    // MARK: Tags from names

    /// <summary>The tag names a template reads, in capitals, and each value; values are null when the name doesn't fit.
    /// One value is null when the name has no such part ("{track? - }").</summary>
    public record ReadResult(IReadOnlyList<string> Names, IReadOnlyList<string?>? Values);

    /// <summary>Tags out of a file name: the template's {tags} are the parts between its text.</summary>
    public static ReadResult Read(string template, TemplateFile file, NameCleanup cleanup)
    {
        var names = new List<string>();
        var pattern = new StringBuilder("^");
        var at = 0;
        foreach (var tag in TagInBraces().Matches(template).Where(m => m.Groups["name"].Length > 0))
        {
            names.Add(tag.Groups["name"].Value.ToUpperInvariant());
            pattern.Append(Regex.Escape(template[at..tag.Index]));
            var text = tag.Groups["text"];
            pattern.Append(text.Success ? $"(?:(.+?){Regex.Escape(text.Value)})?" : "(.+?)");
            at = tag.Index + tag.Length;
        }
        pattern.Append(Regex.Escape(template[at..]));
        pattern.Append('$');
        var stem = Swap(Path.GetFileNameWithoutExtension(file.FileName), cleanup.Swaps);
        var m = Regex.Match(stem, pattern.ToString());
        if (!m.Success)
            return new ReadResult(names, null);
        var values = names.Select((name, i) =>
        {
            if (!m.Groups[i + 1].Success)
                return null;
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
    /// <param name="Folder">Inside the music folder ("Artist/2020 - Album"); null: the template has no folder, or only ones whose
    /// optional tags are empty.</param>
    /// <param name="Stem">Without the file type; it can be empty.</param>
    /// <param name="Empty">The keys the template needs and the file has no value for, or only dots: such a file keeps its name.
    /// An optional tag is among them only when the file name has nothing else.</param>
    public record WriteResult(string? Folder, string Stem, string Name, IReadOnlyList<string> Empty);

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
        if (TagInBraces().Matches(template).Any(m => string.IsNullOrWhiteSpace(m.Groups["name"].Value)))
            return "A {} has no tag name.";
        return Parts(template).SkipLast(1).Any(part => part.Tags.Count == 0 && Clean(part.Text).Length == 0) ? "The template gives no folder name." : null;
    }

    private sealed record PartTag(string Key, bool Optional, bool Empty);

    /// <summary>One folder of a template, or its file name.</summary>
    private sealed class Part
    {
        public string Text { get; set; } = "";
        public List<PartTag> Tags { get; } = [];
    }

    /// <summary>The template's folders and its file name: / and \ both start a new one, also in the text of an optional tag. In a tag they are "-".</summary>
    /// <param name="valueOf">A tag's value; null: every tag has one.</param>
    private static List<Part> Parts(string template, Func<string, string>? valueOf = null)
    {
        List<Part> parts = [new()];
        void Add(string text)
        {
            var split = text.Split('/', '\\');
            parts[^1].Text += split[0];
            parts.AddRange(split.Skip(1).Select(t => new Part { Text = t }));
        }
        var at = 0;
        foreach (Match tag in TagInBraces().Matches(template))
        {
            Add(template[at..tag.Index]);
            at = tag.Index + tag.Length;
            var name = tag.Groups["name"].Value.Trim();
            var text = tag.Groups["text"];
            var value = valueOf?.Invoke(name) ?? "x";
            parts[^1].Tags.Add(new PartTag(TagKeys.Normalize(name), text.Success, value.Length == 0));
            parts[^1].Text += value.Replace('/', '-').Replace('\\', '-');
            if (value.Length > 0)
                Add(text.Value);
        }
        Add(template[at..]);
        return parts;
    }

    /// <summary>False when nothing is left for the file's name, whatever the file: an empty template, or "{album}/".</summary>
    public static bool GivesFileName(string template) => Parts(template)[^1] is var last && (last.Tags.Count > 0 || Clean(last.Text).Length > 0);

    /// <summary>A template with folders is for names only: a file's name has none to read.</summary>
    public static bool HasFolder(string template) => Parts(template).Count > 1;

    /// <summary>A name every system and USB stick can hold.</summary>
    public static string Clean(string name) => BadCharacter().Replace(name, "-").Trim().TrimEnd('.', ' ');

    /// <summary>A file's new name, and folder, from its tags. It keeps its file type.</summary>
    public static WriteResult Write(string template, TemplateFile file)
    {
        var parts = Parts(template, name => NameValue(file, name));
        var empty = new List<string>();
        foreach (var part in parts)
        {
            // Only dots: no name at all. A folder with only optional tags is then left out; a file needs a name
            var nameless = Clean(part.Text).Length == 0;
            empty.AddRange(part.Tags.Where(t => t.Optional ? nameless && part == parts[^1] : nameless || t.Empty).Select(t => t.Key));
        }
        var folders = parts.SkipLast(1).Select(p => Clean(p.Text)).Where(f => f.Length > 0).ToList();
        var stem = Clean(parts[^1].Text);
        return new WriteResult(folders.Count == 0 ? null : string.Join('/', folders), stem, stem + Path.GetExtension(file.FileName), empty.Distinct().ToList());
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
