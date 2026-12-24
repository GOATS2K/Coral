using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Coral.Services.Tagging;

/// <summary>One piece of a template's result: text, a value whose characters a name can't have were replaced, or an empty tag.</summary>
public record TemplatePiece(string Text, TemplatePieceKind Kind = TemplatePieceKind.Text, string? Tag = null);

public enum TemplatePieceKind { Text, Replaced, Empty }

/// <param name="Empty">The tags outside brackets that are empty, in capitals ("ALBUMARTIST"); such a file keeps its name.</param>
/// <param name="Error">The line for a template Coral can't use ("A { has no }.").</param>
public record TemplateResult(IReadOnlyList<TemplatePiece> Pieces, IReadOnlyList<string> Empty, bool Replaced, string? Error)
{
    public string Text => string.Concat(Pieces.Select(p => p.Text));
}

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
/// Templates with curly braces, both ways: tags to a file name ("{albumartist} - {album} ({year})/{track} - {title}")
/// and tags out of a file name. The one engine Web and Desktop use, through the API; Coral.Web's tagPattern.ts
/// draws the same results while the user types.
/// </summary>
public static partial class TagTemplate
{
    private static readonly string[] Modifiers = ["upper", "lower", "caps"];

    /// <summary>What a file or folder name can't hold on Windows, macOS or Linux. Each becomes "-".</summary>
    [GeneratedRegex(@"[\\/:*?""<>|]")]
    private static partial Regex BadChars();

    // A (…) or […] group with a tag in it: when all of its tags are empty, it goes with the space before it
    [GeneratedRegex(@"[\[(][^\[\]()]*\{[^{}]*\}[^\[\]()]*[\])]")]
    private static partial Regex Groups();

    [GeneratedRegex(@"\{\{|\}\}|\{([^{}]*)\}|[{}]|[^{}]+")]
    private static partial Regex Tokens();

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex FourDigits();

    /// <summary>A tag's value for a template: {format}, {filename}, {year} and numbers have rules of their own.</summary>
    private static string Value(TemplateFile file, string name, int? width)
    {
        if (name == "format")
            return Path.GetExtension(file.FileName).TrimStart('.').ToUpperInvariant();
        if (name == "filename")
            return Path.GetFileNameWithoutExtension(file.FileName);
        if (name == "year")
            return FourDigits().Match(file.Tags.GetValueOrDefault(TagKeys.Date) ?? "") is { Success: true } m ? m.Value : "";
        var key = TagKeys.Normalize(name);
        var value = file.Tags.GetValueOrDefault(key) ?? "";
        if (key is not (TagKeys.Track or TagKeys.Disc))
            return value;
        var number = value.Split('/')[0].Trim();
        return number.Length == 0 ? "" : number.PadLeft(width ?? (key == TagKeys.Track ? 2 : 1), '0');
    }

    /// <summary>A file's new name (or folder and name, with "/") from a template.</summary>
    public static TemplateResult Format(string template, TemplateFile file)
    {
        template = template.Replace('\\', '/');
        var empty = new List<string>();
        var replaced = false;
        var output = new List<TemplatePiece>();
        var last = 0;
        foreach (Match group in Groups().Matches(template))
        {
            var plain = Plain(template[last..group.Index], file, empty, ref replaced, out var error);
            if (error != null)
                return new TemplateResult([], empty, replaced, error);
            output.AddRange(plain);

            // What stands in brackets may be missing: its empty tags aren't reported
            var inner = Plain(group.Value[1..^1], file, [], ref replaced, out error);
            if (error != null)
                return new TemplateResult([], empty, replaced, error);
            if (inner.Any(p => p.Kind == TemplatePieceKind.Empty) && inner.All(p => p.Kind == TemplatePieceKind.Empty || p.Text.Trim().Length == 0))
            {
                if (output.Count > 0 && output[^1].Text.EndsWith(' '))
                    output[^1] = output[^1] with { Text = output[^1].Text[..^1] };
            }
            else
            {
                // Spaces left by an empty tag go: "[{label} {format}]" without a label is "[FLAC]"
                var kept = inner.Where((p, i) => p.Kind != TemplatePieceKind.Empty && !(p.Text.Trim().Length == 0
                    && (i == 0 || i == inner.Count - 1 || inner[i - 1].Kind == TemplatePieceKind.Empty || inner[i + 1].Kind == TemplatePieceKind.Empty)));
                output.Add(new TemplatePiece(group.Value[0].ToString()));
                output.AddRange(kept);
                output.Add(new TemplatePiece(group.Value[^1].ToString()));
            }
            last = group.Index + group.Length;
        }
        var rest = Plain(template[last..], file, empty, ref replaced, out var restError);
        if (restError != null)
            return new TemplateResult([], empty, replaced, restError);
        output.AddRange(rest);
        return new TemplateResult(output, empty, replaced, null);
    }

    /// <summary>Text and {tags}, without groups.</summary>
    private static List<TemplatePiece> Plain(string template, TemplateFile file, List<string> empty, ref bool replaced, out string? error)
    {
        error = null;
        var pieces = new List<TemplatePiece>();
        foreach (Match m in Tokens().Matches(template))
        {
            var t = m.Value;
            if (t is "{{" or "}}")
            {
                pieces.Add(new TemplatePiece(t[..1]));
                continue;
            }
            if (t == "{")
            {
                error = "A { has no }.";
                return pieces;
            }
            if (t == "}")
            {
                error = "A } has no {.";
                return pieces;
            }
            if (!m.Groups[1].Success)
            {
                pieces.Add(new TemplatePiece(t));
                continue;
            }
            var parts = m.Groups[1].Value.Split(':').Select(x => x.Trim().ToLowerInvariant()).ToArray();
            var name = parts[0];
            var modifier = parts.Length > 1 ? parts[1] : null;
            if (name.Length == 0)
            {
                error = "A {} has no tag name.";
                return pieces;
            }
            int? width = modifier != null && modifier.All(char.IsAsciiDigit) && modifier.Length > 0 ? int.Parse(modifier, CultureInfo.InvariantCulture) : null;
            if (modifier != null && width == null && !Modifiers.Contains(modifier))
            {
                error = $"Coral does not know {{{m.Groups[1].Value}}}.";
                return pieces;
            }
            var value = Value(file, name, width);
            if (value.Length == 0)
            {
                var tag = name.ToUpperInvariant();
                if (!empty.Contains(tag))
                    empty.Add(tag);
                pieces.Add(new TemplatePiece("", TemplatePieceKind.Empty, tag));
                continue;
            }
            value = modifier switch
            {
                "upper" => value.ToUpperInvariant(),
                "lower" => value.ToLowerInvariant(),
                "caps" => Caps(value),
                _ => value,
            };
            var clean = BadChars().Replace(value, "-");
            if (clean != value)
                replaced = true;
            pieces.Add(new TemplatePiece(clean, clean == value ? TemplatePieceKind.Text : TemplatePieceKind.Replaced));
        }
        return pieces;
    }

    [GeneratedRegex(@"(^|\s)\S")]
    private static partial Regex WordStart();

    private static string Caps(string value) => WordStart().Replace(value.ToLowerInvariant(), m => m.Value.ToUpperInvariant());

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
            return KeepDate(file, key, value);
        }).ToList();
        return new ReadResult(names, values);
    }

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
