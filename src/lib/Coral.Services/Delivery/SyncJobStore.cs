using System.Collections.Concurrent;
using Coral.Dto.Models;

namespace Coral.Services.Delivery;

/// <summary>A track in a sync job, as planned when the job was made.</summary>
/// <param name="Track">The track as clients show it.</param>
/// <param name="SearchText">The server's search keys.</param>
/// <param name="Plan">What the client gets; null when the track is unavailable.</param>
/// <param name="Container">The downloaded file's type.</param>
/// <param name="TranscodeId">The transcode making the file, when it needs one.</param>
/// <param name="StoredFile">The stored file as it was then, when it's delivered as is.</param>
/// <param name="Error">Why the track is unavailable.</param>
public record SyncJobTrack(
    TrackDto Track,
    string SearchText,
    DeliveryPlan? Plan,
    string? Container,
    Guid? TranscodeId,
    FileInfo? StoredFile,
    string? Error);

public record SyncJob(
    Guid Id,
    Guid UserId,
    DateTime CreatedAt,
    SyncJobScope Scope,
    Guid ScopeId,
    DeliveryOptions Options,
    List<SyncJobTrack> Tracks);

/// <summary>
/// Sync jobs live in memory. After a restart a client creates the job again; finished transcodes are
/// found on disk, so that's cheap.
/// </summary>
public interface ISyncJobStore
{
    void Add(SyncJob job);
    SyncJob? Get(Guid id);
    void Remove(Guid id);
}

public class SyncJobStore : ISyncJobStore
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private readonly ConcurrentDictionary<Guid, SyncJob> _jobs = new();

    public void Add(SyncJob job)
    {
        var cutoff = DateTime.UtcNow - Retention;
        foreach (var old in _jobs.Values.Where(j => j.CreatedAt < cutoff))
        {
            _jobs.TryRemove(old.Id, out _);
        }

        _jobs[job.Id] = job;
    }

    public SyncJob? Get(Guid id) => _jobs.GetValueOrDefault(id);

    public void Remove(Guid id) => _jobs.TryRemove(id, out _);
}
