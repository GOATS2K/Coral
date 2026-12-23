using System.Diagnostics;
using Coral.Inference;

namespace Coral.Services.Mixes;

/// <summary>What a mix holds: its named tunes and unknown parts, in order, and how long each part of the work took.</summary>
/// <param name="Steps">Every step's scores; <see cref="TrackScore.Track"/> indexes <paramref name="TrackIds"/>.</param>
public sealed record MixResult(double DurationSeconds, IReadOnlyList<MixSegment> Segments, IReadOnlyList<StepScores> Steps,
    IReadOnlyList<Guid> TrackIds, MixTimes Times);

public sealed record MixTimes(TimeSpan Read, TimeSpan Load, TimeSpan Rough, TimeSpan Exact)
{
    public TimeSpan Total => Read + Load + Rough + Exact;
}

/// <summary>Finds the library's tracks in a mix: reads the mix, searches every fingerprint and names what is sure.</summary>
public interface IMixIdentifier
{
    /// <param name="exclude">Tracks to leave out of the search (tests: tunes "not in the library").</param>
    /// <param name="index">The fingerprints to search; null loads the library's.</param>
    Task<MixResult> IdentifyAsync(string mixPath, MixSearchOptions options, IReadOnlySet<Guid>? exclude = null,
        FingerprintIndex? index = null, CancellationToken cancellationToken = default);

    /// <summary>The library's fingerprints, for a search.</summary>
    Task<FingerprintIndex> LoadIndexAsync(IReadOnlySet<Guid>? exclude = null);
}

public class MixIdentifier(IEmbeddingService store, IChromaReader reader) : IMixIdentifier
{
    public async Task<MixResult> IdentifyAsync(string mixPath, MixSearchOptions options,
        IReadOnlySet<Guid>? exclude = null, FingerprintIndex? index = null, CancellationToken cancellationToken = default)
    {
        var clock = Stopwatch.StartNew();
        var mix = await reader.ReadMixAsync(mixPath, cancellationToken);
        var read = clock.Elapsed;

        clock.Restart();
        index ??= await LoadIndexAsync(exclude);
        var load = clock.Elapsed;

        // The search blocks its own threads; this keeps the caller's free.
        var search = await Task.Run(() => MixMatcher.Search(mix, index, options, cancellationToken), cancellationToken);
        var segments = MixNamer.Name(search.Steps, index.Ids, mix.DurationSeconds);
        return new MixResult(mix.DurationSeconds, segments, search.Steps, index.Ids,
            new MixTimes(read, load, search.Times.Rough, search.Times.Exact));
    }

    public async Task<FingerprintIndex> LoadIndexAsync(IReadOnlySet<Guid>? exclude = null)
    {
        var fingerprints = await store.GetFingerprintsAsync(Chroma.Version);
        if (exclude is { Count: > 0 }) fingerprints = fingerprints.Where(f => !exclude.Contains(f.TrackId)).ToList();
        return FingerprintIndex.Build(fingerprints);
    }
}
