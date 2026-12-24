using System.Collections.Concurrent;
using System.Threading.Channels;
using Coral.Database;
using Coral.Inference;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Services.Mixes;

/// <param name="Missing">Tracks with no fingerprint yet that can still get one.</param>
public sealed record LearnedTracks(int Total, IReadOnlyList<Guid> Missing)
{
    public int Done => Total - Missing.Count;
    public bool Complete => Missing.Count == 0;
}

/// <summary>
/// How far Coral is with the library's fingerprints. A mix is searched only when it is complete: a tune without one would
/// show as "ID - ID". It counts the tracks sound analysis takes (1 to 15 minutes). A track that couldn't be read counts
/// as done, so a broken file never holds a search.
/// </summary>
public class LibraryLearning(IEmbeddingService store, IServiceScopeFactory scopes, TimeProvider time)
{
    private readonly ConcurrentDictionary<Guid, bool> _unreadable = new();
    private readonly Channel<bool> _wanted = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>How fast fingerprints are made, by sound analysis too, and the time left.</summary>
    public AnalysisSpeed Speed { get; } = new(time);

    /// <summary>The fingerprints can't be read or stored: no search can run. Settable for tests.</summary>
    public Func<bool> StoreClosed { get; init; } = () => EmbeddingService.Unavailable != null;

    /// <summary>The track's file is missing or can't be read. It is tried again at the next start.</summary>
    public void GiveUp(Guid trackId) => _unreadable[trackId] = true;

    public bool GaveUp(Guid trackId) => _unreadable.ContainsKey(trackId);

    /// <summary>A mix waits: the missing fingerprints are made now.</summary>
    public void Hurry() => _wanted.Writer.TryWrite(true);

    /// <summary>A mix waits, and <see cref="WantedAsync"/> hasn't told of it yet.</summary>
    public bool Wanted => _wanted.Reader.Count > 0;

    /// <summary>Until a mix waits.</summary>
    public async Task WantedAsync(CancellationToken cancellationToken) => await _wanted.Reader.ReadAsync(cancellationToken);

    public async Task<LearnedTracks> ReadAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var ids = await scope.ServiceProvider.GetRequiredService<CoralDbContext>().Tracks
            .Where(t => t.DurationInSeconds >= AnalysisRequests.MinDurationSeconds && t.DurationInSeconds <= AnalysisRequests.MaxDurationSeconds)
            .Select(t => t.Id).ToListAsync(cancellationToken);
        var known = await store.GetFingerprintedTrackIdsAsync(Chroma.Version);
        return new LearnedTracks(ids.Count, ids.Where(id => !known.Contains(id) && !GaveUp(id)).ToList());
    }
}
