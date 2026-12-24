using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Coral.Services.Mixes;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Workers;

/// <summary>
/// Makes the chroma fingerprint (for finding tracks in a mix) of tracks analysed before Coral made them, or with an
/// older version of it. New tracks get theirs from <see cref="EmbeddingWorker"/>, in the same decode. One track at a
/// time, and only while sound analysis is idle, so it never slows new tracks' analysis. Looks again every hour, for
/// tracks whose fingerprint couldn't be stored. While a mix waits for the library, it starts at once and takes every
/// track without one: a fingerprint needs no analysis model, so this works on a computer that can't analyse.
/// </summary>
public class FingerprintWorker(
    IEmbeddingService store,
    IChromaReader reader,
    EmbeddingWorker analysis,
    IServiceScopeFactory scopeFactory,
    LibraryLearning learning,
    MixQueue mixes,
    TimeProvider timeProvider,
    ILogger<FingerprintWorker> logger) : BackgroundService
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    public static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var hurry = await WaitAsync(FirstDelay, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (hurry) await LearnAllAsync(stoppingToken);
                    else await FingerprintAllAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Couldn't make the fingerprints of tracks analysed before. Trying again in {Delay}.",
                        Interval);
                }
                hurry = await WaitAsync(Interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Until <paramref name="delay"/> is over, or a mix waits for the library (true).</summary>
    private async Task<bool> WaitAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var wanted = learning.WantedAsync(wait.Token);
        var hurry = await Task.WhenAny(wanted, Task.Delay(delay, timeProvider, wait.Token)) == wanted;
        await wait.CancelAsync();
        stoppingToken.ThrowIfCancellationRequested();
        return hurry;
    }

    /// <summary>Every track in the library without a fingerprint, also those sound analysis failed on or never took.</summary>
    public async Task LearnAllAsync(CancellationToken stoppingToken)
    {
        while (!learning.StoreClosed())
        {
            await IdleAsync(stoppingToken);
            // Read again after sound analysis worked: it makes them too
            var missing = (await learning.ReadAsync(stoppingToken)).Missing;
            if (missing.Count == 0) break;
            foreach (var id in missing)
            {
                if (analysis.InFlight > 0) break;
                await FingerprintAsync(id, stoppingToken);
            }
        }
        mixes.Wake();
    }

    private async Task IdleAsync(CancellationToken stoppingToken)
    {
        while (analysis.InFlight > 0) await Task.Delay(BusyWait, timeProvider, stoppingToken);
    }

    /// <summary>One pass: every track without a fingerprint of the current version.</summary>
    public async Task FingerprintAllAsync(CancellationToken stoppingToken)
    {
        if (EmbeddingService.Unavailable != null) return;
        var ids = (await store.GetTrackIdsWithoutFingerprintAsync(Chroma.Version)).Where(id => !learning.GaveUp(id)).ToList();
        if (ids.Count == 0) return;
        logger.LogInformation("Making the fingerprints of {Count} tracks analysed before", ids.Count);

        var made = 0;
        foreach (var id in ids)
        {
            await IdleAsync(stoppingToken);
            if (await FingerprintAsync(id, stoppingToken)) made++;
        }
        logger.LogInformation("Made {Made} fingerprints of {Count} tracks analysed before", made, ids.Count);
    }

    private async Task<bool> FingerprintAsync(Guid id, CancellationToken stoppingToken)
    {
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
            learning.GiveUp(id);
            return false;
        }

        try
        {
            var fingerprint = await reader.FingerprintAsync(path, stoppingToken);
            await store.InsertFingerprintAsync(id, fingerprint);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            learning.GiveUp(id);
            logger.LogWarning("Couldn't make the fingerprint of {Path}: {Error}", path, ex.Message);
            return false;
        }
    }
}
