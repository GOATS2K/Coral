using System.Diagnostics;
using Coral.Database;
using Coral.Inference;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Services.Mixes;

/// <summary>What a mix holds: its named tunes and unknown parts, in order, and how long each part of the work took.</summary>
/// <param name="Steps">Every step's scores; <see cref="TrackScore.Track"/> indexes <paramref name="TrackIds"/>.</param>
public sealed record MixResult(double DurationSeconds, IReadOnlyList<MixSegment> Segments, IReadOnlyList<StepScores> Steps,
    IReadOnlyList<Guid> TrackIds, MixTimes Times);

public sealed record MixTimes(TimeSpan Read, TimeSpan Load, TimeSpan Rough, TimeSpan Exact)
{
    public TimeSpan Total => Read + Load + Rough + Exact;
}

/// <summary>What is found in the mix up to a part's end.</summary>
public sealed record MixPart(MixResult SoFar, int Percent);

/// <summary>Finds the library's tracks in a mix: reads the mix, searches every fingerprint and names what is sure.</summary>
public interface IMixIdentifier
{
    /// <param name="exclude">Tracks to leave out of the search (tests: tunes "not in the library").</param>
    /// <param name="index">The fingerprints to search; null loads the library's.</param>
    /// <param name="progress">Gets the result so far after each part of the mix, as if the mix ended there. The search goes on after it.</param>
    Task<MixResult> IdentifyAsync(string mixPath, MixSearchOptions options, IReadOnlySet<Guid>? exclude = null,
        FingerprintIndex? index = null, Func<MixPart, Task>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>The library's fingerprints, for a search.</summary>
    Task<FingerprintIndex> LoadIndexAsync(IReadOnlySet<Guid>? exclude = null);
}

public class MixIdentifier(IEmbeddingService store, IChromaReader reader, IServiceScopeFactory scopes) : IMixIdentifier
{
    public async Task<MixResult> IdentifyAsync(string mixPath, MixSearchOptions options,
        IReadOnlySet<Guid>? exclude = null, FingerprintIndex? index = null, Func<MixPart, Task>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var clock = Stopwatch.StartNew();
        var mix = await reader.ReadMixAsync(mixPath, cancellationToken);
        var read = clock.Elapsed;

        clock.Restart();
        index ??= await LoadIndexAsync(exclude);
        var load = clock.Elapsed;

        // The search blocks its own threads; this keeps the caller's free.
        return await Task.Run(async () =>
        {
            var search = MixSearch.Empty;
            foreach (var part in MixMatcher.Parts(mix, index, options, cancellationToken))
            {
                search = search.With(part);
                var end = search.Steps[^1].End;
                if (progress != null) await progress(new MixPart(await NameAsync(end), (int)Math.Min(100, 100 * end / mix.DurationSeconds)));
            }
            return await NameAsync(mix.DurationSeconds);

            async Task<MixResult> NameAsync(double duration) => new(duration,
                MixNamer.Name(search.Steps, index.Ids, await TitleKeysAsync(index.Ids, search.Steps), duration), search.Steps, index.Ids,
                new MixTimes(read, load, search.Times.Rough, search.Times.Exact));
        }, cancellationToken);
    }

    /// <summary>
    /// Each track's <see cref="MixNamer.TitleKey"/>, for the tracks the steps ranked. A track that is not in the library
    /// (a test's made-up track) gets its id, so it shares a title with no other.
    /// </summary>
    private async Task<string[]> TitleKeysAsync(IReadOnlyList<Guid> ids, IReadOnlyList<StepScores> steps)
    {
        var ranked = steps.SelectMany(s => s.Ranked).Select(s => ids[s.Track]).Distinct().ToList();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var titles = await db.Tracks.AsNoTracking().Where(t => ranked.Contains(t.Id))
            .Select(t => new { t.Id, t.Title }).ToDictionaryAsync(t => t.Id, t => t.Title);
        return ids.Select(id => titles.TryGetValue(id, out var title) ? MixNamer.TitleKey(title) : id.ToString()).ToArray();
    }

    public async Task<FingerprintIndex> LoadIndexAsync(IReadOnlySet<Guid>? exclude = null)
    {
        var fingerprints = await store.GetFingerprintsAsync(Chroma.Version);
        if (exclude is { Count: > 0 }) fingerprints = fingerprints.Where(f => !exclude.Contains(f.TrackId)).ToList();
        return FingerprintIndex.Build(fingerprints);
    }
}
