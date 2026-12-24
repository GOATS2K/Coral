using System.Text;
using System.Text.RegularExpressions;

namespace Coral.Services.Mixes;

/// <summary>A line of a pasted tracklist. No title: "ID - ID".</summary>
public sealed record TextTune(int Start, bool Over, string? Artist, string? Title);

/// <param name="WithoutTime">Lines left out: they have no time inside the mix.</param>
public sealed record TextTracklist(IReadOnlyList<TextTune> Tunes, int WithoutTime);

/// <summary>
/// A tracklist as text, as people write them under a mix: "04:15 Artist - Title". "w/" starts a tune played over the last
/// one, "ID - ID" is one nobody knows.
/// </summary>
public static partial class TracklistText
{
    [GeneratedRegex(@"[\[(]?(?<![\d:])((?:\d{1,2}:)?\d{1,3}:[0-5]\d)(?![\d:])[\])]?")]
    private static partial Regex Time();

    [GeneratedRegex(@"^w/\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Over();

    /// <summary>"12." or "12)" at the start of a line.</summary>
    [GeneratedRegex(@"^\s*(?:w/|\d{1,3}[.)])\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    [GeneratedRegex(@"^\??id\??(\s*[-–—]\s*\??id\??)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Unknown();

    [GeneratedRegex(@"^(.*?)\s+[-–—]\s+(.*)$")]
    private static partial Regex ArtistAndTitle();

    public static TextTracklist Parse(string text, int durationSeconds)
    {
        var tunes = new List<TextTune>();
        var left = 0;
        foreach (var line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var time = Time().Match(line);
            var over = Over().IsMatch(line);
            int? start = time.Success ? Seconds(time.Groups[1].Value) : over && tunes.Count > 0 ? tunes[^1].Start : null;
            if (start == null || start > durationSeconds)
            {
                left++;
                continue;
            }
            var name = Number().Replace(time.Success ? line.Remove(time.Index, time.Length).Insert(time.Index, " ") : line, "")
                .Trim(' ', '\t', '-', '–', '—', '|', ':');
            // Only a "w/" without a time of its own is played over the last one
            var isOver = over && !time.Success;
            if (name.Length == 0 || Unknown().IsMatch(name))
            {
                tunes.Add(new TextTune(start.Value, isOver, null, null));
                continue;
            }
            var parts = ArtistAndTitle().Match(name);
            tunes.Add(new TextTune(start.Value, isOver, parts.Success ? parts.Groups[1].Value.Trim() : "",
                parts.Success ? parts.Groups[2].Value.Trim() : name));
        }
        return new TextTracklist(tunes.OrderBy(t => t.Start).ToList(), left);
    }

    public static string Format(IEnumerable<TextTune> tunes)
    {
        var text = new StringBuilder();
        foreach (var tune in tunes)
        {
            var name = tune.Title == null ? "ID - ID" : string.IsNullOrEmpty(tune.Artist) ? tune.Title : $"{tune.Artist} - {tune.Title}";
            text.Append(tune.Over ? "w/" : Clock(tune.Start)).Append(' ').Append(name).Append('\n');
        }
        return text.ToString().TrimEnd('\n');
    }

    /// <summary>04:15, and 1:04:15 past the hour.</summary>
    public static string Clock(int seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60:00}:{seconds % 60:00}";

    private static int Seconds(string clock) => clock.Split(':').Aggregate(0, (sum, part) => sum * 60 + int.Parse(part));
}
