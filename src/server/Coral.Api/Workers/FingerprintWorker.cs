using Coral.Api.RemoteControl;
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
/// tracks whose fingerprint couldn't be stored. This pass ends when a mix waits for the library. While a mix waits for the library, it starts at once and takes every
/// track without one: a fingerprint needs no analysis model, so this works on a computer that can't analyse. It then makes
/// as many at once as sound analysis does ("Songs at once"), and one at a time while somebody plays music.
/// </summary>
public class FingerprintWorker(
    IEmbeddingService store,
    IChromaReader reader,
    EmbeddingWorker analysis,
    IServiceScopeFactory scopeFactory,
    LibraryLearning learning,
    MixQueue mixes,
    PlaybackCoordinator playback,
    TimeProvider timeProvider,
    ILogger<FingerprintWorker> logger) : BackgroundService
{
    public static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    public static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(10);

    /// <summary>Somebody plays music. Settable for tests.</summary>
    public Func<bool> Playing { get; init; } = () => playback.AnyPlaying;

    private int AtOnce => Playing() ? 1 : analysis.MaxConcurrentInstances;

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
            await LearnAsync(missing, stoppingToken);
        }
        mixes.Wake();
    }

    /// <summary>
    /// Makes the tracks' fingerprints, <see cref="AtOnce"/> at a time, until sound analysis has work. One reader takes the
    /// files from the disk one after another, so a hard disk never jumps between them.
    /// </summary>
    private async Task LearnAsync(IReadOnlyList<Guid> ids, CancellationToken stoppingToken)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var files = SequentialFilePrefetcher.Start(await FilesAsync(ids, stoppingToken), f => f.Path, cancellationToken: reading.Token);
        var running = new List<Task>();
        try
        {
            await foreach (var file in files.ReadAllAsync(stoppingToken))
            {
                if (analysis.InFlight > 0) break;
                while (running.Count >= AtOnce) running.Remove(await Task.WhenAny(running));
                running.Add(FingerprintAsync(file, stoppingToken));
            }
        }
        finally
        {
            await reading.CancelAsync();
            await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private sealed record TrackFile(Guid Id, string Path);

    private async Task<List<TrackFile>> FilesAsync(IReadOnlyList<Guid> ids, CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CoralDbContext>().Tracks.Where(t => ids.Contains(t.Id))
            .Select(t => new TrackFile(t.Id, t.AudioFile.FilePath)).ToListAsync(stoppingToken);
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
            // LearnAllAsync takes over: it makes the rest, a few at once
            if (learning.Wanted) break;
            // A deleted track's embedding goes with the next scan
            if ((await FilesAsync([id], stoppingToken)).FirstOrDefault() is not { } file) learning.GiveUp(id);
            else if (await FingerprintAsync(file, stoppingToken)) made++;
        }
        logger.LogInformation("Made {Made} fingerprints of {Count} tracks analysed before", made, ids.Count);
    }

    private async Task<bool> FingerprintAsync(TrackFile file, CancellationToken stoppingToken)
    {
        var (id, path) = file;
        // An offline folder's files wait for the next start
        if (!File.Exists(path))
        {
            learning.GiveUp(id);
            return false;
        }

        try
        {
            var fingerprint = await reader.FingerprintAsync(path, stoppingToken);
            await store.InsertFingerprintAsync(id, fingerprint);
            learning.Speed.Finished();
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
