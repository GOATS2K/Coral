namespace Coral.Inference;

/// <summary>
/// Picks how an estimated tempo is written, so it matches the BPM tags already in the library. A tempo can be read as
/// it is, at half or at double, and DJ software tags a genre with one of them: drum and bass at 174 rather than 87,
/// some hip hop at 184 rather than 92. The estimate is written as the reading that the most tagged tracks nearby
/// share: the same album first, then the same genre.
/// </summary>
public static class LibraryTempo
{
    /// <summary>Tagged tracks the album needs before it is used. With fewer, the genre's tags are used.</summary>
    public const int MinAlbumTags = 3;

    /// <summary>A tag counts for a reading when it is this close (relative).</summary>
    private const double Tolerance = 0.04;

    // 2/3 and 3/2 (a beat felt in threes) were measured too: they fixed some drum and bass tracks and broke more trip
    // hop ones, so they are left out.
    private static readonly double[] Readings = [1, 2, 0.5];

    /// <summary>Tempos tags hold (MusicalKeys.ParseBpm's range is 20 to 400; real music is well inside this).</summary>
    private const double Lowest = 40, Highest = 250;

    /// <summary>
    /// The reading of <paramref name="bpm"/> that the most of <paramref name="albumTags"/> (when there are at least
    /// <see cref="MinAlbumTags"/>) or else of <paramref name="genreTags"/> are close to. Ties and no match keep
    /// <paramref name="bpm"/>, so a library with no tags gets the estimate as it is.
    /// </summary>
    public static double Choose(double bpm, IReadOnlyCollection<double> albumTags, IReadOnlyCollection<double> genreTags)
    {
        var tags = albumTags.Count >= MinAlbumTags ? albumTags : genreTags;
        if (tags.Count == 0) return bpm;

        var best = bpm;
        var bestCount = 0;
        foreach (var reading in Readings)
        {
            var candidate = bpm * reading;
            if (candidate is < Lowest or > Highest) continue;
            var count = tags.Count(t => Math.Abs(t - candidate) <= Tolerance * candidate);
            if (count > bestCount)
            {
                bestCount = count;
                best = candidate;
            }
        }

        return Math.Round(best, 1);
    }
}
