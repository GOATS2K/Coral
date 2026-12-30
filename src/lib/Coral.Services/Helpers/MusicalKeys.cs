using System.Globalization;
using System.Text.RegularExpressions;
using Coral.Database.Models;

namespace Coral.Services.Helpers;

/// <summary>A key and BPM read from a file's tags. Either may be null.</summary>
public sealed record KeyAndBpmTags(string? MusicalKey, double? Bpm);

/// <summary>
/// Musical keys as Camelot codes ("8A" is A minor, "8B" C major): reading the key tags DJ tools write, and the
/// distance between two keys on the Camelot wheel.
/// </summary>
public static partial class MusicalKeys
{
    /// <summary>
    /// Tag fields that hold a key, as ATL names them: INITIALKEY (Serato and Rekordbox in FLAC, and Serato's MP4 atom
    /// ----:com.apple.iTunes:INITIALKEY, which ATL 7.22 also names INITIALKEY), TKEY (ID3, MP3 and AIFF; Serato also
    /// writes it in FLAC) and KEY.
    /// </summary>
    private static readonly string[] KeyFields = ["INITIALKEY", "TKEY", "KEY"];

    private static readonly string[] BpmFields = ["BPM", "TBPM"];

    private static readonly Dictionary<string, int> PitchClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["C"] = 0, ["B#"] = 0, ["C#"] = 1, ["Db"] = 1, ["D"] = 2, ["D#"] = 3, ["Eb"] = 3, ["E"] = 4, ["Fb"] = 4,
        ["F"] = 5, ["E#"] = 5, ["F#"] = 6, ["Gb"] = 6, ["G"] = 7, ["G#"] = 8, ["Ab"] = 8, ["A"] = 9, ["A#"] = 10,
        ["Bb"] = 10, ["B"] = 11, ["Cb"] = 11,
    };

    [GeneratedRegex(@"^0?(?<number>[1-9]|1[0-2])(?<letter>[AB])$", RegexOptions.IgnoreCase)]
    private static partial Regex CamelotPattern();

    [GeneratedRegex(@"^0?(?<number>[1-9]|1[0-2])(?<letter>[MD])$", RegexOptions.IgnoreCase)]
    private static partial Regex OpenKeyPattern();

    [GeneratedRegex(@"^(?<note>[A-G])(?<accidental>[#b♯♭]?)\s*(?<mode>m|min|minor|maj|major)?$", RegexOptions.IgnoreCase)]
    private static partial Regex NotePattern();

    /// <summary>The Camelot code of a key: the tonic's pitch class (0 = C) and its mode.</summary>
    public static string FromPitchClass(int tonic, bool minor)
    {
        // The wheel is the circle of fifths: 1A is Ab minor and 1B is B major.
        var anchor = minor ? 8 : 11;
        var number = (tonic - anchor + 12) % 12 * 7 % 12 + 1;
        return $"{number}{(minor ? 'A' : 'B')}";
    }

    /// <summary>
    /// Reads a key tag as Camelot: note names ("Am", "G#m", "Ebm", "C", "F# minor"), Camelot ("8A", "08A") or
    /// Open Key ("1m", "1d"). Null for anything else.
    /// </summary>
    public static string? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();

        var camelot = CamelotPattern().Match(text);
        if (camelot.Success)
            return $"{int.Parse(camelot.Groups["number"].Value, CultureInfo.InvariantCulture)}{char.ToUpperInvariant(camelot.Groups["letter"].Value[0])}";

        var openKey = OpenKeyPattern().Match(text);
        if (openKey.Success)
        {
            // Open Key 1d is C major (8B), 1m is A minor (8A): Camelot is Open Key plus 7.
            var number = (int.Parse(openKey.Groups["number"].Value, CultureInfo.InvariantCulture) + 6) % 12 + 1;
            var minor = char.ToLowerInvariant(openKey.Groups["letter"].Value[0]) == 'm';
            return $"{number}{(minor ? 'A' : 'B')}";
        }

        var note = NotePattern().Match(text);
        if (!note.Success) return null;
        var accidental = note.Groups["accidental"].Value switch { "♯" => "#", "♭" => "b", var a => a.ToLowerInvariant() == "b" ? "b" : a };
        if (!PitchClasses.TryGetValue(note.Groups["note"].Value + accidental, out var pitchClass)) return null;
        var mode = note.Groups["mode"].Value.ToLowerInvariant();
        return FromPitchClass(pitchClass, mode is "m" or "min" or "minor");
    }

    /// <summary>
    /// Steps between two Camelot keys: around the wheel (0 to 6), plus 1 when one is minor and the other major.
    /// So the relative major or minor is 1, and the farthest key is 7. Null when either is unknown.
    /// </summary>
    public static int? Distance(string? a, string? b)
    {
        if (!TryRead(a, out var numberA, out var minorA) || !TryRead(b, out var numberB, out var minorB)) return null;
        var steps = Math.Abs(numberA - numberB);
        return Math.Min(steps, 12 - steps) + (minorA == minorB ? 0 : 1);
    }

    /// <summary>The key and BPM in a file's tags, as ATL reads them.</summary>
    public static KeyAndBpmTags ReadTags(ATL.Track track)
    {
        string? key = null;
        foreach (var field in KeyFields)
        {
            key = Parse(Field(track, field));
            if (key != null) break;
        }

        double? bpm = track.BPM is > 0 ? track.BPM : null;
        foreach (var field in BpmFields)
        {
            if (bpm != null) break;
            bpm = ParseBpm(Field(track, field));
        }

        return new KeyAndBpmTags(key, bpm);
    }

    /// <summary>A BPM tag ("174", "128.00", "86,5"), or null when it isn't a tempo from 20 to 400.</summary>
    public static double? ParseBpm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim().Replace(',', '.');
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var bpm) && bpm is >= 20 and <= 400
            ? Math.Round(bpm, 2)
            : null;
    }

    /// <summary>
    /// Sets a track's key and BPM from its tags. A key or BPM Coral estimated stays when the file has no such tag.
    /// </summary>
    public static void Apply(Track track, KeyAndBpmTags tags)
    {
        if (tags.MusicalKey != null)
        {
            track.MusicalKey = tags.MusicalKey;
            track.MusicalKeySource = MusicalKeySource.Tag;
        }
        else if (track.MusicalKeySource == MusicalKeySource.Tag)
        {
            // The tag is gone. The next analysis estimates one.
            track.MusicalKey = null;
            track.MusicalKeySource = null;
        }

        if (tags.Bpm != null)
        {
            track.Bpm = tags.Bpm;
            track.BpmSource = BpmSource.Tag;
        }
        else if (track.BpmSource is BpmSource.Tag or null)
        {
            // The tag is gone. The next analysis estimates one.
            track.Bpm = null;
            track.BpmSource = null;
        }
    }

    /// <summary>A key's place in the order 1A, 1B, 2A and so on. An unknown key comes last.</summary>
    public static int Place(string? key) => TryRead(key, out var number, out var minor) ? number * 2 + (minor ? 0 : 1) : int.MaxValue;

    /// <summary>
    /// A key's place in a list that starts from a track in <paramref name="from"/>: the same key, one and two steps up the
    /// wheel, one down, the relative major or minor, then the rest upwards. An unknown key comes last.
    /// </summary>
    public static int PlaceFrom(string? from, string? key)
    {
        if (!TryRead(from, out var start, out var startMinor) || !TryRead(key, out var number, out var minor)) return int.MaxValue;
        var up = (number - start + 12) % 12;
        if (minor != startMinor) return up == 0 ? 4 : 20 + up;
        return up switch { <= 2 => up, 11 => 3, _ => 5 + up };
    }

    private static string? Field(ATL.Track track, string name) =>
        track.AdditionalFields.FirstOrDefault(f => string.Equals(f.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static bool TryRead(string? camelot, out int number, out bool minor)
    {
        number = 0;
        minor = false;
        if (camelot == null) return false;
        var match = CamelotPattern().Match(camelot);
        if (!match.Success) return false;
        number = int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture);
        minor = char.ToUpperInvariant(match.Groups["letter"].Value[0]) == 'A';
        return true;
    }
}
