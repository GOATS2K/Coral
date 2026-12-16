using Coral.Database.Models;

namespace Coral.Dto.Models;

/// <summary>A track's musical key in two notations, and where it came from.</summary>
public record TrackKeyDto
{
    /// <summary>The Camelot code, "1A" to "12B": A for minor keys, B for major keys ("8A" is A minor).</summary>
    public string Camelot { get; init; } = null!;

    /// <summary>
    /// The traditional name, like "A minor", "G# minor" or "Db major". Spelled with the fewest sharps or flats; the
    /// two ties are "Eb minor" and "F# major".
    /// </summary>
    public string Name { get; init; } = null!;

    /// <summary>Tag: read from the file's key tag (written by a DJ tool). Estimated: estimated by Coral.</summary>
    public MusicalKeySource Source { get; init; }
}

/// <summary>A track's mood scores, each from 0 (not at all) to 1 (very), from Coral's mood models.</summary>
public record TrackMoodDto
{
    public float Aggressive { get; init; }
    public float Relaxed { get; init; }
    public float Happy { get; init; }
}
