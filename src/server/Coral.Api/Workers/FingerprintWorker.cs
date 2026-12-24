using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Workers;

/// <summary>
/// Makes the chroma fingerprint (for finding tracks in a mix) of tracks analysed before Coral made them, or with an
/// older version of it. New tracks get theirs from <see cref="EmbeddingWorker"/>, in the same decode. One track at a
/// time, and only while sound analysis is idle, so it never slows new tracks' analysis. Looks again every hour, for
/// tracks whose fingerprint couldn't be stored.
/// </summary>
public class FingerprintWorker(
    IEmbeddingService store,
    IChromaReader reader,
    EmbeddingWorker analysis,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<FingerprintWorker> logger) : BackgroundService
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    public static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(10);

    /// <summary>Tracks that couldn't be read since the start: they are tried again at the next start.</summary>
    private readonly HashSet<Guid> _failed = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(FirstDelay, timeProvider, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await FingerprintAllAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Couldn't make the fingerprints of tracks analysed before. Trying again in {Delay}.",
                        Interval);
                }
                await Task.Delay(Interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>One pass: every track without a fingerprint of the current version.</summary>
    public async Task FingerprintAllAsync(CancellationToken stoppingToken)
    {
        if (EmbeddingService.Unavailable != null) return;
        var ids = (await store.GetTrackIdsWithoutFingerprintAsync(Chroma.Version)).Where(id => !_failed.Contains(id)).ToList();
        if (ids.Count == 0) return;
        logger.LogInformation("Making the fingerprints of {Count} tracks analysed before", ids.Count);

        var made = 0;
        foreach (var id in ids)
        {
            while (analysis.InFlight > 0)
                await Task.Delay(BusyWait, timeProvider, stoppingToken);

            string? path;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
                path = await context.Tracks.Where(t => t.Id == id).Select(t => t.AudioFile.FilePath)
                    .FirstOrDefaultAsync(stoppingToken);
            }
            // A deleted track's embedding goes with the next scan; an offline folder's files wait for the next start.
            if (path == null || !File.Exists(path))
            {
                _failed.Add(id);
                continue;
            }

            try
            {
                var fingerprint = await reader.FingerprintAsync(path, stoppingToken);
                await store.InsertFingerprintAsync(id, fingerprint);
                made++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _failed.Add(id);
                logger.LogWarning("Couldn't make the fingerprint of {Path}: {Error}", path, ex.Message);
            }
        }
        logger.LogInformation("Made {Made} fingerprints of {Count} tracks analysed before", made, ids.Count);
    }
}
