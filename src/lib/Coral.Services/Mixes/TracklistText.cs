using System.Text;
using System.Text.RegularExpressions;

namespace Coral.Services.Mixes;

/// <summary>A line of a pasted tracklist. No title: "ID - ID".</summary>
/// <param name="Maybe">Nobody is sure: the name ends with "(?)".</param>
public sealed record TextTune(int Start, bool Over, string? Artist, string? Title, bool Maybe = false);

/// <param name="WithoutTime">Lines left out: they have no time inside the mix.</param>
public sealed record TextTracklist(IReadOnlyList<TextTune> Tunes, int WithoutTime);

/// <summary>
/// A tracklist as text, as people write them under a mix: "04:15 Artist - Title". "w/" starts a tune played over the last
/// one, "ID - ID" is one nobody knows, and "(?)" after a name says nobody is sure.
/// </summary>
public static partial class TracklistText
{
    [GeneratedRegex(@"[\[(]?(?<![\d:])((?:\d{1,2}:)?\d{1,3}:[0-5]\d)(?![\d:])[\])]?")]
    private static partial Regex Time();

    [GeneratedRegex(@"^w/\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Over();

    /// <summary>"12." or "12)" at the start of a line.</summary>
    [GeneratedRegex(@"^\s*(?:w/|\d{1,3}[.)](?!\d))\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    [GeneratedRegex(@"^\??id\??(\s*[-–—]\s*\??id\??)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Unknown();

    [GeneratedRegex(@"^(.*?)\s+[-–—]\s+(.*)$")]
    private static partial Regex ArtistAndTitle();

    /// <summary>A number with no sign after it: "01 Artist - Title". Artists start with numbers too, see <see cref="Parse"/>.</summary>
    [GeneratedRegex(@"^#?(\d{1,3})(?:\s*[-–—:|])?\s+(?=\S)")]
    private static partial Regex BareNumber();

    /// <summary>"(?)" at the end, also before a "[Label]".</summary>
    [GeneratedRegex(@"\s*[(\[]\?+[)\]](?=\s*(?:\[[^\[\]]*\]\s*)*$)")]
    private static partial Regex Unsure();

    [GeneratedRegex(@"^(.*\S)\s*\[([^\[\]]*)\]$")]
    private static partial Regex LastBrackets();

    /// <summary>What stands in brackets names a version of the tune: "[VIP]", "[Someone Remix]", "[2019 Edit]".</summary>
    [GeneratedRegex(@"^(?:feat|ft)\b|^live (?:at|in|from)\b|\b(?:remix|mix|mixed|vip|edit|version|dub|bootleg|rework|refix|flip|mashup|instrumental|acapella|acappella|live|remaster|remastered|demo)(?:\s+\d{1,4})?$", RegexOptions.IgnoreCase)]
    private static partial Regex Version();

    /// <summary>The title without the "[Label]"s at its end. A version in brackets stays: it is a tune of its own.</summary>
    public static string WithoutLabel(string title)
    {
        while (LastBrackets().Match(title) is { Success: true } last && !Version().IsMatch(last.Groups[2].Value.Trim())) title = last.Groups[1].Value;
        return title;
    }

    /// <summary>A line with a time: what is left of it is the tune's name.</summary>
    private sealed record Line(int Start, bool Over, string Name);

    public static TextTracklist Parse(string text, int durationSeconds)
    {
        var lines = new List<Line>();
        var left = 0;
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var time = Time().Match(line);
            var over = Over().IsMatch(line);
            int? start = time.Success ? Seconds(time.Groups[1].Value) : over && lines.Count > 0 ? lines[^1].Start : null;
            if (start == null || start > durationSeconds)
            {
                left++;
                continue;
            }
            var name = Number().Replace(time.Success ? line.Remove(time.Index, time.Length).Insert(time.Index, " ") : line, "")
                .Trim(' ', '\t', '-', '–', '—', '|', ':');
            // Only a "w/" without a time of its own is played over the last one
            lines.Add(new Line(start.Value, over && !time.Success, name));
        }

        // Numbers with no sign after them count the lines only when every line has one and they go up with the lines
        var numbers = lines.Where(l => !l.Over).Select(l => BareNumber().Match(l.Name)).Select(m => m.Success ? int.Parse(m.Groups[1].Value) : -1).ToList();
        var numbered = numbers.Count > 1 && numbers[0] >= 0 && numbers[^1] <= numbers.Count + left &&
            numbers.Zip(numbers.Skip(1)).All(n => n.First < n.Second);

        var tunes = new List<TextTune>();
        foreach (var line in lines)
        {
            var name = numbered && !line.Over ? BareNumber().Replace(line.Name, "") : line.Name;
            var maybe = Unsure().IsMatch(name);
            name = Unsure().Replace(name, "").Trim();
            if (name.Length == 0 || Unknown().IsMatch(WithoutLabel(name)))
            {
                tunes.Add(new TextTune(line.Start, line.Over, null, null));
                continue;
            }
            var parts = ArtistAndTitle().Match(name);
            tunes.Add(new TextTune(line.Start, line.Over, parts.Success ? parts.Groups[1].Value.Trim() : "",
                parts.Success ? parts.Groups[2].Value.Trim() : name, maybe));
        }
        return new TextTracklist(tunes.OrderBy(t => t.Start).ToList(), left);
    }

    public static string Format(IEnumerable<TextTune> tunes)
    {
        var text = new StringBuilder();
        foreach (var tune in tunes)
        {
            var name = tune.Title == null ? "ID - ID" : string.IsNullOrEmpty(tune.Artist) ? tune.Title : $"{tune.Artist} - {tune.Title}";
            text.Append(tune.Over ? "w/" : Clock(tune.Start)).Append(' ').Append(name).Append(tune.Maybe && tune.Title != null ? " (?)" : "").Append('\n');
        }
        return text.ToString().TrimEnd('\n');
    }

    /// <summary>04:15, and 1:04:15 past the hour.</summary>
    public static string Clock(int seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60:00}:{seconds % 60:00}";

    private static int Seconds(string clock) => clock.Split(':').Aggregate(0, (sum, part) => sum * 60 + int.Parse(part));
}
