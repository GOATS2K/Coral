using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Mixes;

/// <summary>A mix whose turn it is.</summary>
public sealed record MixToSearch(Guid Id, Guid TrackId, string Title, string Path);

/// <summary>What became of the mixes that wait for the library.</summary>
/// <param name="Released">The tracks of the mixes that go on now.</param>
/// <param name="StillWaiting">Some still wait: the library isn't known yet.</param>
public sealed record ReleasedMixes(IReadOnlyList<Guid> Released, bool StillWaiting);

/// <summary>
/// The queue of mixes to search, and what a search's result does to a tracklist. What to change is decided when the result
/// is saved: the user may have edited or removed the list while the search ran.
/// </summary>
public class MixSearches(CoralDbContext context, LibraryLearning learning, ILogger<MixSearches> logger)
{
    /// <summary>At the start: a search that was stopped starts again, unless a user edited the list since.</summary>
    public async Task RecoverAsync(CancellationToken cancellationToken)
    {
        var stopped = context.MixTracklists.Where(m => m.State == MixState.Searching || m.State == MixState.Waiting);
        await stopped.Where(m => m.Edited).ExecuteUpdateAsync(set => set.SetProperty(m => m.State, MixState.Ready), cancellationToken);
        await stopped.ExecuteUpdateAsync(set => set.SetProperty(m => m.State, MixState.Waiting), cancellationToken);
        var waiting = await context.MixTracklists.CountAsync(m => m.State == MixState.Waiting || m.State == MixState.Learning, cancellationToken);
        if (waiting > 0) logger.LogInformation("{Count} mixes still wait for their tracklist", waiting);
    }

    /// <summary>The mixes that waited for the library go on when it is complete.</summary>
    public async Task<ReleasedMixes> ReleaseAsync(ISet<Guid> told, CancellationToken cancellationToken)
    {
        var waiting = await context.MixTracklists.Where(m => m.State == MixState.Learning && m.TrackId != null)
            .Select(m => new { m.Id, TrackId = m.TrackId!.Value, m.Track!.Title }).ToListAsync(cancellationToken);
        if (waiting.Count == 0 || learning.StoreClosed()) return new ReleasedMixes([], false);
        var learned = await learning.ReadAsync(cancellationToken);
        if (!learned.Complete)
        {
            foreach (var mix in waiting.Where(m => told.Add(m.Id)))
                logger.LogInformation("Finding the tracks in {Title} waits for the library. {Done} of {Total} tracks are ready.",
                    mix.Title, learned.Done, learned.Total);
            return new ReleasedMixes([], true);
        }
        await context.MixTracklists.Where(m => m.State == MixState.Learning)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.State, MixState.Waiting), cancellationToken);
        return new ReleasedMixes(waiting.Select(m => m.TrackId).ToList(), false);
    }

    /// <summary>The mix that waits longest, now Searching. Null when none waits.</summary>
    public async Task<MixToSearch?> NextAsync(CancellationToken cancellationToken)
    {
        while (!learning.StoreClosed())
        {
            var next = await context.MixTracklists.Where(m => m.State == MixState.Waiting && m.TrackId != null).OrderBy(m => m.UpdatedAt)
                .Select(m => new MixToSearch(m.Id, m.TrackId!.Value, m.Track!.Title, m.Track.AudioFile.FilePath))
                .FirstOrDefaultAsync(cancellationToken);
            if (next == null) return null;
            var taken = await context.MixTracklists.Where(m => m.Id == next.Id && m.State == MixState.Waiting)
                .ExecuteUpdateAsync(set => set.SetProperty(m => m.State, MixState.Searching), cancellationToken);
            if (taken > 0) return next;
        }
        return null;
    }

    /// <param name="state"><see cref="MixState.Failed"/> or <see cref="MixState.SearchFailed"/>.</param>
    public Task FailAsync(MixToSearch mix, MixState state) => context.MixTracklists.Where(m => m.Id == mix.Id && m.State == MixState.Searching)
        .ExecuteUpdateAsync(set => set.SetProperty(m => m.State, state));

    /// <summary>The tracklist a search's result makes.</summary>
    public async Task<IReadOnlyList<FoundTune>> BuildAsync(MixResult result) =>
        TracklistBuilder.Build(result, await context.TunesAsync(TracklistBuilder.TracksToRead(result)));

    /// <summary>
    /// Saves what a search found. A list nobody edited gets the new lines. In an edited one the user's lines stay, and
    /// Coral's own lines between them are made anew. A list removed since stays removed.
    /// </summary>
    public async Task SaveAsync(MixToSearch mix, IReadOnlyList<FoundTune> found)
    {
        while (true)
        {
            context.ChangeTracker.Clear();
            var list = await context.MixTracklists.Include(m => m.Tunes).ThenInclude(t => t.Matches).FirstOrDefaultAsync(m => m.Id == mix.Id);
            if (list == null || list.State is MixState.NotAMix or MixState.Removed) return;
            if (list.Edited)
            {
                RenewCoralsLines(list, found);
                NameFreeLines(list, found);
            }
            else Replace(list, found);
            list.State = MixState.Ready;
            list.Revision++;
            try
            {
                await context.SaveChangesAsync();
                return;
            }
            catch (DbUpdateConcurrencyException)
            {
                logger.LogInformation("The tracklist of {Title} changed. Saving again.", mix.Title);
            }
        }
    }

    private static void Replace(MixTracklist list, IReadOnlyList<FoundTune> found)
    {
        list.Tunes.Clear();
        foreach (var tune in found) Add(list, tune, tune.Start);
        SetOrder(list);
    }

    /// <summary>
    /// Makes each stretch between two of the user's lines anew, when Coral named a line in it. A stretch of only "ID - ID"
    /// lines keeps them: they can be from a tracklist the user pasted.
    /// </summary>
    private static void RenewCoralsLines(MixTracklist list, IReadOnlyList<FoundTune> found)
    {
        var lines = list.Tunes.Where(t => !t.Over).OrderBy(t => t.Order).ToList();
        for (var first = 0; first < lines.Count; first++)
        {
            var stretch = lines.Skip(first).TakeWhile(t => !t.ByUser).ToList();
            if (stretch.Any(t => t.HasName))
            {
                var next = first + stretch.Count;
                foreach (var line in stretch) list.Tunes.Remove(line);
                AddFound(list, found, first > 0 ? lines[first - 1] : null, next < lines.Count ? lines[next] : null,
                    stretch[0].StartSeconds, next < lines.Count ? lines[next].StartSeconds : list.DurationInSeconds);
            }
            // Past the stretch and the user's line that ends it
            first += stretch.Count;
        }
        SetOrder(list);
    }

    /// <summary>Adds the found tunes from <paramref name="start"/> to <paramref name="end"/>, between two of the user's lines.</summary>
    private static void AddFound(MixTracklist list, IReadOnlyList<FoundTune> found, MixTune? before, MixTune? after, int start, int end)
    {
        var tunes = found.Where(t =>
        {
            var shared = Math.Min(t.End, end) - Math.Max(t.Start, start);
            return shared >= TracklistBuilder.MinUnknownSeconds || (shared > 0 && shared == t.End - t.Start);
        }).ToList();
        // The user's own tunes, which Coral heard a little longer or earlier than their lines say
        if (tunes.Count > 0 && SameTitle(tunes[0], before)) tunes.RemoveAt(0);
        if (tunes.Count > 0 && SameTitle(tunes[^1], after)) tunes.RemoveAt(tunes.Count - 1);
        // Something always plays at the start of the mix
        if (tunes.Count == 0 && before == null) tunes.Add(new FoundTune(start, end, null, false, []));
        for (var i = 0; i < tunes.Count; i++)
            Add(list, tunes[i], i == 0 && before == null ? start : Math.Max(tunes[i].Start, start));
    }

    private static bool SameTitle(FoundTune tune, MixTune? line) =>
        tune.Track != null && line is { HasName: true } && MixNamer.TitleKey(tune.Track.Title) == MixNamer.TitleKey(line.Title!);

    private static void Add(MixTracklist list, FoundTune tune, int start)
    {
        var line = new MixTune { StartSeconds = start };
        Name(line, tune);
        list.Tunes.Add(line);
    }

    private static void SetOrder(MixTracklist list)
    {
        var order = 0;
        foreach (var line in list.Tunes.OrderBy(t => t.StartSeconds).ThenBy(t => t.Over).ToList()) line.Order = order++;
    }

    private static void NameFreeLines(MixTracklist list, IReadOnlyList<FoundTune> found)
    {
        var lines = list.Tunes.OrderBy(t => t.Order).ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.HasName || line.ByUser) continue;
            var start = line.StartSeconds;
            var end = lines.End(i, list.DurationInSeconds);
            var near = new[] { i - 1, i + 1 }.Where(n => n >= 0 && n < lines.Count && lines[n].HasName)
                .Select(n => MixNamer.TitleKey(lines[n].Title!)).ToHashSet();
            // A line Coral can't name still gets the tracks it can be
            var best = found.Where(t => t.Track == null ? t.Matches.Count > 0 : !near.Contains(MixNamer.TitleKey(t.Track.Title)))
                .Select(t => new { Tune = t, Shared = Math.Min(t.End, end) - Math.Max(t.Start, start) })
                .Where(t => t.Shared > 0 && 2 * t.Shared >= end - start)
                .OrderByDescending(t => t.Shared).FirstOrDefault();
            if (best != null) Name(line, best.Tune);
        }
    }

    private static void Name(MixTune line, FoundTune tune)
    {
        line.TrackId = tune.Track?.Id;
        line.Artist = tune.Track?.Artist;
        line.Title = tune.Track?.Title;
        line.Maybe = tune.Maybe;
        line.SetMatches(tune.Matches);
    }
}
