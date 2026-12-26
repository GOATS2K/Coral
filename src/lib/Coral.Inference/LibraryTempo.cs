namespace Coral.Inference;

/// <summary>
/// Picks how an estimated tempo is written, so it matches the BPM tags already in the library. A tempo can be read as
/// it is, at half or at double, and DJ software tags a genre with one of them: drum and bass at 174 rather than 87,
/// some hip hop at 184 rather than 92. The estimate is written as the reading that the most tagged tracks nearby
/// share: the same album first, then the same artists, then the same genre. When the estimator also found a tempo at 3/2 of the estimate
/// (<see cref="BpmEstimate.Faster"/>), that tempo is written instead when more of those tags agree with it.
/// </summary>
public static class LibraryTempo
{
    /// <summary>Tagged tracks the album, or else its artists, need before they are used. With fewer, the genre's tags are used.</summary>
    public const int MinNearTags = 3;

    /// <summary>A tag counts for a reading when it is this close (relative).</summary>
    private const double Tolerance = 0.04;

    // 2/3 and 3/2 of every estimate (a beat felt in threes) were measured too: they fixed some drum and bass tracks and
    // broke more trip hop ones, so they are left out. Only the estimator's own 3/2 tempo is tried, when its pulse is
    // almost as strong.
    private static readonly double[] Readings = [1, 2, 0.5];

    /// <summary>Tempos tags hold (MusicalKeys.ParseBpm's range is 20 to 400; real music is well inside this).</summary>
    private const double Lowest = 40, Highest = 250;

    /// <summary>
    /// The reading of <paramref name="bpm"/> that the most of <paramref name="nearTags"/> (the album's or the artists', when there are at least
    /// <see cref="MinNearTags"/>) or else of <paramref name="genreTags"/> are close to. Ties and no match keep
    /// <paramref name="bpm"/>, so a library with no tags gets the estimate as it is. The reading of
    /// <paramref name="faster"/> is taken only when strictly more tags are close to it.
    /// </summary>
    public static double Choose(double bpm, IReadOnlyCollection<double> nearTags, IReadOnlyCollection<double> genreTags,
        double? faster = null)
    {
        var tags = nearTags.Count >= MinNearTags ? nearTags : genreTags;
        if (tags.Count == 0) return bpm;

        var estimate = BestReading(bpm, tags);
        if (faster is not { } other) return Math.Round(estimate.Bpm, 1);

        var alternative = BestReading(other, tags);
        var best = alternative.Count > estimate.Count ? alternative : estimate;
        return Math.Round(best.Bpm, 1);
    }

    /// <summary>The reading of <paramref name="bpm"/> the most tags are close to, and how many.</summary>
    private static Reading BestReading(double bpm, IReadOnlyCollection<double> tags)
    {
        var best = new Reading(bpm, 0);
        foreach (var factor in Readings)
        {
            var candidate = bpm * factor;
            if (candidate is < Lowest or > Highest) continue;
            var count = tags.Count(t => Math.Abs(t - candidate) <= Tolerance * candidate);
            if (count > best.Count) best = new Reading(candidate, count);
        }

        return best;
    }

    private sealed record Reading(double Bpm, int Count);

    /// <summary>
    /// The usual tempos of a genre, to use as its tags when the library has none for it. Only drum and bass and jungle:
    /// their two-step is what comes out at 2/3 or half, and they keep to a narrow range.
    /// </summary>
    public static IReadOnlyCollection<double> UsualTempos(string? genre) =>
        genre != null && FastGenres.Any(g => genre.Contains(g, StringComparison.OrdinalIgnoreCase)) ? [165, 174] : [];

    private static readonly string[] FastGenres =
        ["drum & bass", "drum and bass", "drum n bass", "drum'n'bass", "drum 'n' bass", "drum&bass", "dnb", "d&b", "jungle", "neurofunk"];
}
