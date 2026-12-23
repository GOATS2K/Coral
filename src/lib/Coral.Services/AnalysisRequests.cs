using Coral.Services.Indexer;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.ChannelWrappers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

/// <summary>"Analyse again" for one track or a whole album: key, BPM, mood and embedding.</summary>
public interface IAnalysisRequests
{
    /// <summary>Queues the track. Null when it is not in the library, 0 when its length is out of range.</summary>
    Task<int?> AnalyseTrack(Guid trackId, CancellationToken cancellationToken = default);

    /// <summary>Queues the album's tracks of an analysable length. Null when the album is not in the library.</summary>
    Task<int?> AnalyseAlbum(Guid albumId, CancellationToken cancellationToken = default);
}

public class AnalysisRequests(CoralDbContext context, IEmbeddingService embeddingService, IEmbeddingChannel channel)
    : IAnalysisRequests
{
    /// <summary>Tracks shorter than this aren't analysed.</summary>
    public const int MinDurationSeconds = 60;

    /// <summary>Tracks longer than this aren't analysed.</summary>
    public const int MaxDurationSeconds = 60 * 15;

    public async Task<int?> AnalyseTrack(Guid trackId, CancellationToken cancellationToken = default)
    {
        if (!await context.Tracks.AnyAsync(t => t.Id == trackId, cancellationToken))
            return null;
        return await Queue(context.Tracks.Where(t => t.Id == trackId), cancellationToken);
    }

    public async Task<int?> AnalyseAlbum(Guid albumId, CancellationToken cancellationToken = default)
    {
        if (await AlbumRedirects.Resolve(context, albumId, cancellationToken) is not { } id)
            return null;
        return await Queue(context.Tracks.Where(t => t.AlbumId == id), cancellationToken);
    }

    /// <summary>
    /// Queues the tracks of an analysable length with Reanalyse, so ones with an embedding are analysed too. Their
    /// failures are cleared first: a track that failed once is otherwise never tried again. Tags still win over the
    /// estimates (<see cref="TrackAnalysisStore"/>).
    /// </summary>
    private async Task<int> Queue(IQueryable<Track> tracks, CancellationToken cancellationToken)
    {
        var queued = await tracks
            .Where(t => t.DurationInSeconds >= MinDurationSeconds && t.DurationInSeconds <= MaxDurationSeconds)
            .Include(t => t.AudioFile)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (queued.Count == 0) return 0;

        await embeddingService.ClearFailedEmbeddingsAsync(queued.Select(t => t.Id));
        foreach (var track in queued)
            await channel.GetWriter().WriteAsync(new EmbeddingJob(track, null, Reanalyse: true), cancellationToken);
        return queued.Count;
    }
}
