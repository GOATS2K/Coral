namespace Coral.Services.Mixes;

/// <summary>A track that may be the one playing.</summary>
/// <param name="Position">Where in the track the best step's window starts, in seconds.</param>
public sealed record MixCandidate(Guid TrackId, float Score, float Tempo, bool Pitch, float Position);

/// <summary>
/// A part of the mix: a named tune, or unknown. A named tune has one or more candidates: the tracks within 0.005 of
/// the first, and every track with the same title (another edition of the tune).
/// </summary>
public sealed record MixSegment(double Start, double End, IReadOnlyList<MixCandidate> Candidates)
{
    public bool Known => Candidates.Count > 0;
}

/// <summary>
/// Names a tune only when the scores leave no doubt; everything else is unknown. Per step, the group is every track
/// within <see cref="GroupWidth"/> of the first, and every track that shares a title with one of them
/// (<see cref="TitleKey"/>: another edition of the same tune is no rival). Its lead is the first score minus the best
/// score of another title.
/// A group is named when it is first:
/// <list type="bullet">
/// <item>for 3 steps in a row with a score of at least 0.985 and a lead of 0.015, or 0.97 and 0.03; or</item>
/// <item>for 4 steps in a row with a score of at least 0.99 while its position in the track moves on with the mix
/// (15 s times the tempo a step, within <see cref="PositionTolerance"/>).</item>
/// </list>
/// A group stays first while at least one title is in the group at every step since the run began. When none is left,
/// the run ends, and the next one starts at the first step where the new title is first. Named steps in a row are
/// one segment, named after the titles that were in every step's group.
/// Two segments of the same track with at most two steps between them, and a position that moved on with the mix,
/// are one.
/// </summary>
public static class MixNamer
{
    public const float GroupWidth = 0.005f;
    public const double PositionTolerance = 4;

    private sealed record Rule(int Steps, float Score, float Lead, bool Moves);

    private static readonly Rule[] Rules =
    [
        new(3, 0.985f, 0.015f, false),
        new(3, 0.97f, 0.03f, false),
        new(4, 0.99f, 0f, true),
    ];

    private const int MaxMergeGap = 2;

    /// <summary>Named steps in a row, from <paramref name="First"/> to <paramref name="Last"/>.</summary>
    private sealed record Run(int First, int Last);

    private sealed record Step(StepScores Scores, TrackScore[] Group, IReadOnlySet<string> Titles, float Lead)
    {
        public TrackScore Top => Group[0];
    }

    /// <param name="titles">Each track's <see cref="TitleKey"/>, by the index in <paramref name="ids"/>.</param>
    public static IReadOnlyList<MixSegment> Name(IReadOnlyList<StepScores> steps, IReadOnlyList<Guid> ids,
        IReadOnlyList<string> titles, double durationSeconds)
    {
        var summary = steps.Select(s => Summarise(s, titles)).ToArray();
        var named = new bool[summary.Length];
        foreach (var rule in Rules)
            for (var k = 0; k + rule.Steps <= summary.Length; k++)
            {
                var holds = true;
                HashSet<string>? shared = null;
                for (var i = k; i < k + rule.Steps && holds; i++)
                {
                    var step = summary[i];
                    holds = step != null && step.Top.Score >= rule.Score && step.Lead >= rule.Lead &&
                            (i == k || !rule.Moves || MovesOn(summary[i - 1]!, step));
                    if (!holds) break;
                    if (shared == null) shared = [.. step!.Titles];
                    else shared.IntersectWith(step!.Titles);
                    holds = shared.Count > 0;
                }
                if (!holds) continue;
                for (var i = k; i < k + rule.Steps; i++) named[i] = true;
            }

        // Named steps in a row, while a title stays in every step's group
        var runs = new List<Run>();
        for (var k = 0; k < summary.Length; k++)
        {
            if (!named[k]) continue;
            if (runs.Count == 0 || runs[^1].Last != k - 1)
            {
                runs.Add(new Run(k, k));
                continue;
            }
            var run = runs[^1];
            if (Shared(summary, named, run.First, k).Count > 0)
            {
                runs[^1] = run with { Last = k };
                continue;
            }
            // The new run starts where the new title became first
            var title = titles[summary[k]!.Top.Track];
            var start = k;
            while (start - 1 > run.First && titles[summary[start - 1]!.Top.Track] == title) start--;
            runs[^1] = run with { Last = start - 1 };
            runs.Add(new Run(start, k));
        }

        // The same track again after a short gap where nothing was named
        for (var i = runs.Count - 1; i > 0; i--)
        {
            var before = runs[i - 1];
            var after = runs[i];
            if (after.First - before.Last - 1 > MaxMergeGap) continue;
            var a = summary[before.Last]!;
            var b = summary[after.First]!;
            if (a.Top.Track != b.Top.Track || !MovesOn(a, b, after.First - before.Last)) continue;
            if (!Shared(summary, named, before.First, before.Last).Overlaps(Shared(summary, named, after.First, after.Last))) continue;
            runs[i - 1] = before with { Last = after.Last };
            runs.RemoveAt(i);
        }

        var segments = new List<MixSegment>();
        var cursor = 0.0;
        foreach (var run in runs)
        {
            var first = run.First;
            var last = run.Last;
            var shared = Shared(summary, named, first, last);
            var best = Enumerable.Range(first, last - first + 1).Where(k => named[k]).Select(k => summary[k]!)
                .MaxBy(s => s.Group.Where(t => shared.Contains(titles[t.Track])).Max(t => t.Score))!;
            var start = steps[first].Start;
            if (start > cursor) segments.Add(new MixSegment(cursor, start, []));
            var candidates = best.Group
                .Where(s => shared.Contains(titles[s.Track]))
                .Select(s => new MixCandidate(ids[s.Track], s.Score, s.Tempo, s.Pitch, s.Position))
                .ToArray();
            segments.Add(new MixSegment(start, steps[last].End, candidates));
            cursor = Math.Max(cursor, steps[last].End);
        }
        if (cursor < durationSeconds) segments.Add(new MixSegment(cursor, durationSeconds, []));
        return segments;
    }

    /// <summary>A title to compare editions by: lower case, without anything in brackets ("Song (Radio Edit)" is "song").</summary>
    public static string TitleKey(string title)
    {
        var key = new System.Text.StringBuilder(title.Length);
        var depth = 0;
        foreach (var c in title)
        {
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth = Math.Max(0, depth - 1);
            else if (depth == 0) key.Append(char.ToLowerInvariant(c));
        }
        var words = key.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // A title that is all brackets keeps them
        return words.Length > 0 ? string.Join(' ', words) : title.Trim().ToLowerInvariant();
    }

    private static Step? Summarise(StepScores scores, IReadOnlyList<string> titles)
    {
        if (scores.Ranked.Count == 0) return null;
        var top = scores.Ranked[0].Score;
        var close = scores.Ranked.TakeWhile(s => s.Score >= top - GroupWidth).Select(s => titles[s.Track]).ToHashSet();
        var group = scores.Ranked.Where(s => close.Contains(titles[s.Track])).ToArray();
        var next = scores.Ranked.FirstOrDefault(s => !close.Contains(titles[s.Track]))?.Score ?? 0;
        return new Step(scores, group, close, top - next);
    }

    /// <summary>The titles in the group of every named step from <paramref name="first"/> to <paramref name="last"/>.</summary>
    private static HashSet<string> Shared(Step?[] summary, bool[] named, int first, int last)
    {
        var shared = new HashSet<string>(summary[first]!.Titles);
        for (var k = first + 1; k <= last; k++)
            if (named[k]) shared.IntersectWith(summary[k]!.Titles);
        return shared;
    }

    /// <summary>
    /// The top track of <paramref name="after"/> was, <paramref name="steps"/> steps before, at a position that moved
    /// on with the mix since.
    /// </summary>
    private static bool MovesOn(Step before, Step after, int steps = 1) =>
        MovesOn(before.Scores, after.Scores, after.Top.Track, steps);

    /// <summary>The track's position moved on with the mix over <paramref name="steps"/> steps.</summary>
    internal static bool MovesOn(StepScores before, StepScores after, int track, int steps)
    {
        var earlier = before.Ranked.FirstOrDefault(s => s.Track == track);
        var later = after.Ranked.FirstOrDefault(s => s.Track == track);
        if (earlier == null || later == null) return false;
        var expected = steps * MixSearchOptions.StepSeconds * (earlier.Tempo + later.Tempo) / 2;
        return Math.Abs(later.Position - earlier.Position - expected) <= PositionTolerance;
    }
}
