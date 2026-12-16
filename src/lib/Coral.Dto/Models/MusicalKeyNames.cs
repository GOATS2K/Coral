namespace Coral.Dto.Models;

/// <summary>The 24 keys: Camelot code and traditional name, from one table, so every app shows the same text.</summary>
public static class MusicalKeyNames
{
    /// <summary>
    /// Camelot code → traditional name. Each name uses the fewest sharps or flats (G# minor, Db major, C# minor);
    /// for the two ties (6 each) Eb minor and F# major.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ByCamelot = new Dictionary<string, string>
    {
        ["1A"] = "G# minor", ["2A"] = "Eb minor", ["3A"] = "Bb minor", ["4A"] = "F minor",
        ["5A"] = "C minor", ["6A"] = "G minor", ["7A"] = "D minor", ["8A"] = "A minor",
        ["9A"] = "E minor", ["10A"] = "B minor", ["11A"] = "F# minor", ["12A"] = "C# minor",
        ["1B"] = "B major", ["2B"] = "F# major", ["3B"] = "Db major", ["4B"] = "Ab major",
        ["5B"] = "Eb major", ["6B"] = "Bb major", ["7B"] = "F major", ["8B"] = "C major",
        ["9B"] = "G major", ["10B"] = "D major", ["11B"] = "A major", ["12B"] = "E major",
    };

    /// <summary>The traditional name of a Camelot code. The code itself when it isn't one of the 24.</summary>
    public static string Name(string camelot) => ByCamelot.TryGetValue(camelot, out var name) ? name : camelot;
}
