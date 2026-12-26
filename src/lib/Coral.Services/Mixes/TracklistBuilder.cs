namespace Coral.Services.Mixes;

/// <summary>What the rules read of a library track. <paramref name="Artist"/>: its main artists in one line.</summary>
public sealed record TuneInfo(Guid Id, string Artist, string Title);

/// <summary>A line of the tracklist as Coral found it. No <paramref name="Track"/>: "ID - ID".</summary>
/// <param name="Matches">The tracks it can be, best first. An "ID - ID" line can have some too.</param>
public sealed record FoundTune(int Start, int End, TuneInfo? Track, bool Maybe, IReadOnlyList<Guid> Matches);

/// <summary>
/// Makes a tracklist from a search's result. The rules, in order:
/// <list type="number">
/// <item>A named part grows over the unknown steps beside it while its title stays within
/// <see cref="MixNamer.GroupWidth"/> of the first.</item>
/// <item>A "(Mixed)" track gives way to the original when both are the same recording.</item>
/// <item>Two parts in a row of the same recording are one line when they are back to back: a loop makes its position jump.
/// With an unknown part between them, they are when the position moved on with the mix.</item>
/// <item>In an unknown part, a title that is close to the first in <see cref="MaybeSteps"/> steps is a "Maybe", when the
/// steps close together cover <see cref="MinUnknownSeconds"/>. When it
/// can be more than <see cref="MaxMaybeMatches"/> tracks, and was never clearly ahead of them (<see cref="ClearLead"/>), it
/// is an "ID - ID" line that keeps those matches.</item>
/// <item>A tune plays on past a step or two that no track fits, when it is heard again where it would be by then.</item>
/// <item>The rest is "ID - ID" from <see cref="MinUnknownSeconds"/>. After a shorter gap the tune before runs on.</item>
/// </list>
/// Same recording: the same artist and <see cref="RecordingKey"/>, and a close score or the same position moving on. A
/// remix or VIP is a tune of its own.
/// </summary>
public static class TracklistBuilder
{
    /// <summary>
    /// "Maybe" and the matches. Measured on four real mixes (99 known tunes) against a library of 28,230 tracks: with 3
    /// steps and 0.96 it gives all 8 tunes the namer left out and 3 wrong ones; with 4 steps 5 right and none wrong.
    /// </summary>
    public const int MaybeSteps = 3;
    public const float MaybeScore = 0.96f;

    /// <summary>
    /// Measured on six mixes with a known tracklist, with many tunes the library doesn't have: all 11 right ones had 1 or 2
    /// matches, 25 of the 28 wrong ones 6 to 10.
    /// </summary>
    public const int MaxMaybeMatches = 3;

    /// <summary>
    /// A "Maybe" with more matches must be this far ahead of every other title in <see cref="ClearLeadSteps"/> steps.
    /// Measured on ten mixes against the names their owner gave: all 5 right ones had 2 or more such steps, the 10 wrong
    /// ones had 1 at most. Being first in most steps proves nothing: 4 of the wrong ones were.
    /// </summary>
    public const float ClearLead = 0.01f;
    public const int ClearLeadSteps = 2;

    public const int MinUnknownSeconds = 30;

    /// <summary>
    /// A tune that is known already plays on at this score, at the position where it would be by now. Real blends give 0.98
    /// and more, an unreleased tune over the end of another gave 0.96.
    /// </summary>
    public const float PlaysOnScore = 0.97f;

    public const int MaxMatches = 10;

    /// <summary>Steps of a "Maybe" with at most this many others between them are one line.</summary>
    private const int MaxStepsBetween = 2;

    /// <summary>A named or "Maybe" part, from step <paramref name="First"/> to <paramref name="Last"/>.</summary>
    /// <param name="Titles">The <see cref="MixNamer.TitleKey"/>s it goes by.</param>
    private sealed record Part(int First, int Last, TuneInfo Track, bool Maybe, IReadOnlySet<string> Titles);

    /// <summary>A track close to the first of a step.</summary>
    private sealed record CloseTrack(int Step, TuneInfo Track, float Score)
    {
        public string Title { get; } = MixNamer.TitleKey(Track.Title);
    }

    /// <summary>The tracks the rules need to know: each step's closest, and the named ones.</summary>
    public static IReadOnlyList<Guid> TracksToRead(MixResult result) => result.Steps
        .SelectMany(s => Close(s).Select(t => result.TrackIds[t.Track]))
        .Concat(result.Segments.SelectMany(s => s.Candidates).Select(c => c.TrackId))
        .Distinct().ToList();

    /// <param name="tracks">Of <see cref="TracksToRead"/>. A track that is gone from the library is left out.</param>
    public static IReadOnlyList<FoundTune> Build(MixResult result, IReadOnlyDictionary<Guid, TuneInfo> tracks)
    {
        var mix = new Search(result, tracks);
        var parts = Join(mix, result.Segments.Where(s => s.Known).Select(s => Named(mix, s)).OfType<Part>().ToList());
        parts = PlayOn(mix, WithMaybes(mix, parts));

        var duration = (int)result.DurationSeconds;
        var lines = new List<FoundTune>();
        var cursor = 0;
        for (var i = 0; i <= parts.Count; i++)
        {
            var part = i < parts.Count ? parts[i] : null;
            var start = part == null ? duration : (int)result.Steps[part.First].Start;
            if (start - cursor >= MinUnknownSeconds || (part == null && lines.Count == 0))
                lines.Add(new FoundTune(cursor, start, null, false, []));
            if (part == null) break;
            // The first tune starts the list; later a short gap belongs to the tune before.
            var matches = Matches(mix, parts, i);
            var maybe = part.Maybe && (matches.Count <= MaxMaybeMatches || mix.IsAhead(part));
            lines.Add(new FoundTune(lines.Count == 0 ? 0 : start, 0, part.Maybe && !maybe ? null : part.Track, maybe, matches));
            cursor = (int)result.Steps[part.Last].End;
        }
        return lines.Select((l, i) => l with { End = i + 1 < lines.Count ? lines[i + 1].Start : duration }).ToList();
    }

    /// <summary>A title to tell recordings apart: lower case, without "(Mixed)" or "[Mixed]". Other brackets stay.</summary>
    public static string RecordingKey(string title) =>
        string.Join(' ', title.ToLowerInvariant().Replace("(mixed)", " ").Replace("[mixed]", " ")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static bool IsMixed(string title) =>
        title.Contains("(mixed)", StringComparison.OrdinalIgnoreCase) || title.Contains("[mixed]", StringComparison.OrdinalIgnoreCase);

    private static bool SameName(TuneInfo a, TuneInfo b) =>
        string.Equals(a.Artist, b.Artist, StringComparison.OrdinalIgnoreCase) && RecordingKey(a.Title) == RecordingKey(b.Title);

    /// <summary>The tracks within <see cref="MixNamer.GroupWidth"/> of the step's first.</summary>
    private static IEnumerable<TrackScore> Close(StepScores step) => step.Ranked.Count == 0
        ? []
        : step.Ranked.TakeWhile(t => t.Score >= step.Ranked[0].Score - MixNamer.GroupWidth);

    /// <summary>A search's steps with the tracks' names.</summary>
    private sealed class Search(MixResult result, IReadOnlyDictionary<Guid, TuneInfo> tracks)
    {
        public IReadOnlyList<StepScores> Steps => result.Steps;
        private readonly Dictionary<Guid, int> _index = result.TrackIds.Select((id, i) => new { Id = id, Index = i }).ToDictionary(x => x.Id, x => x.Index);

        public TuneInfo? Info(Guid id) => tracks.GetValueOrDefault(id);

        /// <summary>A step's close tracks that are still in the library.</summary>
        public IEnumerable<CloseTrack> CloseTo(int step) => Close(Steps[step])
            .Select(t => Info(result.TrackIds[t.Track]) is { } track ? new CloseTrack(step, track, t.Score) : null).OfType<CloseTrack>();

        public bool HasTitle(int step, IReadOnlySet<string> titles) =>
            CloseTo(step).Any(t => titles.Contains(t.Title));

        public bool MovesOn(Guid track, int before, int after) => _index.TryGetValue(track, out var i) &&
            MixNamer.MovesOn(Steps[before], Steps[after], i, after - before);

        /// <summary>The part's title is clearly ahead of all others in enough of its steps.</summary>
        public bool IsAhead(Part part) => Steps.Skip(part.First).Take(part.Last - part.First + 1)
            .Count(s => Lead(s, part.Titles) >= ClearLead) >= ClearLeadSteps;

        /// <summary>How far the titles are ahead of the best other one. A track that is not in <see cref="TracksToRead"/> counts as another.</summary>
        private float Lead(StepScores step, IReadOnlySet<string> titles)
        {
            if (step.Ranked.Count == 0 || !IsOne(step.Ranked[0])) return 0;
            return step.Ranked[0].Score - (step.Ranked.FirstOrDefault(t => !IsOne(t))?.Score ?? 0);
            bool IsOne(TrackScore t) => Info(result.TrackIds[t.Track]) is { } track && titles.Contains(MixNamer.TitleKey(track.Title));
        }

        public bool PlaysOn(Guid track, int before, int after) => MovesOn(track, before, after) &&
            Steps[after].Ranked.First(t => t.Track == _index[track]).Score >= PlaysOnScore;
    }

    private static Part? Named(Search mix, MixSegment segment)
    {
        var first = (int)Math.Round(segment.Start / MixSearchOptions.StepSeconds);
        var last = (int)Math.Round((segment.End - MixSearchOptions.WindowSeconds) / MixSearchOptions.StepSeconds);
        var candidates = segment.Candidates.Select(c => mix.Info(c.TrackId) is { } track ? new CloseTrack(first, track, c.Score) : null).OfType<CloseTrack>().ToList();
        if (candidates.Count == 0) return null;
        var shown = candidates[0];
        if (IsMixed(shown.Track.Title))
        {
            var original = candidates.FirstOrDefault(c => !IsMixed(c.Track.Title) && SameName(c.Track, shown.Track) &&
                (c.Score >= shown.Score - MixNamer.GroupWidth ||
                 Enumerable.Range(first, last - first).Any(k => mix.MovesOn(c.Track.Id, k, k + 1))));
            if (original != null) shown = original;
        }
        return new Part(first, last, shown.Track, false, candidates.Select(c => c.Title).ToHashSet());
    }

    /// <summary>Grows each part over the unknown steps beside it, then joins the ones that are one line.</summary>
    private static List<Part> Join(Search mix, List<Part> parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var first = parts[i].First;
            var last = parts[i].Last;
            var from = i == 0 ? 0 : parts[i - 1].Last + 1;
            var to = i + 1 < parts.Count ? parts[i + 1].First - 1 : mix.Steps.Count - 1;
            // Tunes are found late more often than they end early, so the later part takes a shared step first
            while (first > from && mix.HasTitle(first - 1, parts[i].Titles)) first--;
            while (last < to && mix.HasTitle(last + 1, parts[i].Titles) &&
                   !(i + 1 < parts.Count && mix.HasTitle(last + 1, parts[i + 1].Titles))) last++;
            parts[i] = parts[i] with { First = first, Last = last };
        }
        for (var i = parts.Count - 1; i > 0; i--)
        {
            var a = parts[i - 1];
            var b = parts[i];
            var backToBack = mix.Steps[b.First].Start - mix.Steps[a.Last].End < MinUnknownSeconds;
            if (!SameName(a.Track, b.Track) ||
                !(backToBack || mix.MovesOn(a.Track.Id, a.Last, b.First) || mix.MovesOn(b.Track.Id, a.Last, b.First))) continue;
            parts[i - 1] = a with
            {
                Last = b.Last,
                Track = IsMixed(a.Track.Title) ? b.Track : a.Track,
                Titles = a.Titles.Union(b.Titles).ToHashSet(),
            };
            parts.RemoveAt(i);
        }
        return parts;
    }

    /// <summary>Moves each part's end past the steps where a blend hides its tune.</summary>
    private static List<Part> PlayOn(Search mix, List<Part> parts)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            var end = i + 1 < parts.Count ? parts[i + 1].First : mix.Steps.Count;
            var last = parts[i].Last;
            for (var k = last + 1; k < end && k - last - 1 <= MaxStepsBetween; k++)
                if (mix.PlaysOn(parts[i].Track.Id, last, k)) last = k;
            parts[i] = parts[i] with { Last = last };
        }
        return parts;
    }

    private static List<Part> WithMaybes(Search mix, List<Part> named)
    {
        var all = new List<Part>();
        for (var i = 0; i <= named.Count; i++)
        {
            var before = i > 0 ? named[i - 1] : null;
            var after = i < named.Count ? named[i] : null;
            all.AddRange(Maybes(mix, (before?.Last ?? -1) + 1, (after?.First ?? mix.Steps.Count) - 1, before, after));
            if (after != null) all.Add(after);
        }
        return all;
    }

    /// <summary>The "Maybe"s of an unknown part: the strongest title, then what is left before and after it.</summary>
    private static IEnumerable<Part> Maybes(Search mix, int first, int last, Part? before, Part? after)
    {
        if (last - first + 1 < MaybeSteps) return [];
        var best = Enumerable.Range(first, last - first + 1)
            .SelectMany(mix.CloseTo)
            .Where(t => before?.Titles.Contains(t.Title) != true && after?.Titles.Contains(t.Title) != true)
            .GroupBy(t => t.Title)
            .Select(g => new { Title = g.Key, Tracks = g.ToList(), Steps = g.Select(t => t.Step).Distinct().Order().ToList(), Score = g.Max(t => t.Score) })
            .Where(g => g.Steps.Count >= MaybeSteps && g.Score >= MaybeScore)
            .Select(g => new { g.Title, g.Tracks, g.Steps, g.Score, Run = Runs(g.Steps).MaxBy(r => r.Count)! })
            // The line covers its longest run: it must be as long as an "ID - ID" line can be
            .Where(g => mix.Steps[g.Run[^1]].End - mix.Steps[g.Run[0]].Start >= MinUnknownSeconds)
            .OrderByDescending(g => g.Steps.Count).ThenByDescending(g => g.Score)
            .FirstOrDefault();
        if (best == null) return [];

        var run = best.Run;
        var shown = best.Tracks.MaxBy(t => t.Score)!.Track;
        if (IsMixed(shown.Title)) shown = best.Tracks.Select(t => t.Track).FirstOrDefault(t => !IsMixed(t.Title) && SameName(t, shown)) ?? shown;
        var part = new Part(run[0], run[^1], shown, true, new HashSet<string> { best.Title });
        return Maybes(mix, first, part.First - 1, before, part).Append(part).Concat(Maybes(mix, part.Last + 1, last, part, after));
    }

    private static List<List<int>> Runs(List<int> steps)
    {
        var runs = new List<List<int>>();
        foreach (var step in steps)
            if (runs.Count > 0 && step - runs[^1][^1] - 1 <= MaxStepsBetween) runs[^1].Add(step);
            else runs.Add([step]);
        return runs;
    }

    /// <summary>
    /// The tracks a line can be: close to the first in at least one of its steps, with a best score of
    /// <see cref="MaybeScore"/>, and no neighbour's title. A recording counts once. The best one is first, then the ones
    /// with the most steps.
    /// </summary>
    private static List<Guid> Matches(Search mix, List<Part> parts, int index)
    {
        var part = parts[index];
        var near = new HashSet<string>();
        if (index > 0) near.UnionWith(parts[index - 1].Titles);
        if (index + 1 < parts.Count) near.UnionWith(parts[index + 1].Titles);
        var others = Enumerable.Range(part.First, part.Last - part.First + 1)
            .SelectMany(mix.CloseTo)
            .Where(t => !SameName(t.Track, part.Track) && !near.Contains(t.Title))
            .GroupBy(t => new { Artist = t.Track.Artist.ToLowerInvariant(), Title = RecordingKey(t.Track.Title) })
            .Where(g => g.Max(t => t.Score) >= MaybeScore)
            .OrderByDescending(g => g.Select(t => t.Step).Distinct().Count()).ThenByDescending(g => g.Max(t => t.Score))
            .Select(g => g.OrderBy(t => IsMixed(t.Track.Title)).ThenByDescending(t => t.Score).First().Track.Id);
        return others.Prepend(part.Track.Id).Take(MaxMatches).ToList();
    }
}
