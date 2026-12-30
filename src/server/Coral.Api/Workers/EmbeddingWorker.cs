using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Mixes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Coral.Api.Workers;

public class EmbeddingWorker : BackgroundService
{
    /// <summary>Tracks shorter than this aren't analysed.</summary>
    public const int MinDurationSeconds = AnalysisRequests.MinDurationSeconds;

    /// <summary>Tracks longer than this aren't analysed.</summary>
    public const int MaxDurationSeconds = AnalysisRequests.MaxDurationSeconds;

    private int _inFlight;

    /// <summary>Tracks waiting for or undergoing analysis right now. 0 when sound analysis is idle.</summary>
    public int InFlight => Volatile.Read(ref _inFlight);

    /// <summary>
    /// Tracks queued with <see cref="EmbeddingJob.Reanalyse"/> whose new result isn't stored yet, with how many of
    /// their jobs are open. They have an embedding, so the status counts them as remaining through this.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, int> _reanalysing = new();

    /// <summary>
    /// Every job read from <see cref="_channel"/>, in order. The intake loop reads the channel as jobs arrive, so the
    /// worker sees each "Analyse again" job the moment it is queued.
    /// </summary>
    private readonly Channel<EmbeddingJob> _queue = Channel.CreateUnbounded<EmbeddingJob>(
        new UnboundedChannelOptions { SingleWriter = true, SingleReader = true });

    private readonly IEmbeddingChannel _channel;
    private readonly ILogger<EmbeddingWorker> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ITrackAnalyser _analyser;
    private readonly IEmbeddingService _embeddingService;
    private readonly IEmbeddingModelDownloader _modelDownloader;
    private readonly TimeProvider _timeProvider;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly LibraryLearning _learning;
    private readonly ConcurrentDictionary<Guid, byte> _activeTrackIds = new();

    /// <summary>
    /// Tracks in <see cref="_queue"/>. Each hourly scan queues every track without an embedding again, so without this
    /// the queue of a big library would grow by all of them every hour.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, byte> _waiting = new();
    private SemaphoreSlim _semaphore;

    public EmbeddingWorker(
        IEmbeddingChannel channel,
        ILogger<EmbeddingWorker> logger,
        IServiceScopeFactory scopeFactory,
        ITrackAnalyser analyser,
        IEmbeddingService embeddingService,
        IEmbeddingModelDownloader modelDownloader,
        TimeProvider timeProvider,
        IHostApplicationLifetime lifetime,
        LibraryLearning learning,
        IOptions<ServerConfiguration> config)
    {
        _channel = channel;
        _logger = logger;
        _scopeFactory = scopeFactory;
        _analyser = analyser;
        _embeddingService = embeddingService;
        _modelDownloader = modelDownloader;
        _timeProvider = timeProvider;
        _lifetime = lifetime;
        _learning = learning;
        Speed = new AnalysisSpeed(timeProvider);
        MaxConcurrentInstances = config.Value.Inference.MaxConcurrentInstances;
        _semaphore = new SemaphoreSlim(MaxConcurrentInstances);
    }

    /// <summary>
    /// Tracks queued to be analysed again, or being analysed again, whose new result isn't stored yet.
    /// </summary>
    public bool IsReanalysing(Guid trackId) => _reanalysing.ContainsKey(trackId);

    /// <summary>How fast tracks are analysed, and the time left.</summary>
    public AnalysisSpeed Speed { get; }

    /// <summary>How many tracks are analysed at once: the configured value, or the last one set through onboarding.</summary>
    public int MaxConcurrentInstances { get; private set; }

    /// <summary>
    /// Updates the concurrency limit. Called by OnboardingController.
    /// In-flight operations will continue using the previous semaphore until they complete.
    /// </summary>
    public void UpdateConcurrency(int maxConcurrentInstances)
    {
        _logger.LogInformation("Updating inference concurrency to {Count}", maxConcurrentInstances);
        MaxConcurrentInstances = maxConcurrentInstances;
        _semaphore = new SemaphoreSlim(maxConcurrentInstances);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Embedding worker started!");

        // Runs during the model download too, so queued jobs count from the start.
        var intake = IntakeLoopAsync(stoppingToken);

        if (!await EnsureModelWithRetriesAsync(stoppingToken))
        {
            await intake;
            return;
        }

        var prefetched = Channel.CreateBounded<EmbeddingJob>(new BoundedChannelOptions(SequentialFilePrefetcher.DefaultAhead)
        {
            SingleWriter = true,
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        var prefetcher = PrefetchLoopAsync(prefetched.Writer, stoppingToken);
        var dispatcher = DispatchLoopAsync(prefetched.Reader, stoppingToken);

        try
        {
            await Task.WhenAll(intake, prefetcher, dispatcher);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is shutting down. Nothing is logged here: by now the logging providers may be disposed
            // (EventLog on Windows throws ObjectDisposedException).
            return;
        }

        if (!stoppingToken.IsCancellationRequested)
            _logger.LogWarning("Embedding worker stopped: its queue was closed.");
    }

    /// <summary>First wait after a failed model download; it doubles after each failure, up to <see cref="MaxRetryDelay"/>.</summary>
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromHours(1);

    /// <summary>
    /// Downloads the model, retrying with backoff until it's there. A failure must not escape ExecuteAsync: that
    /// stops the whole host. Queued jobs wait in the channel meanwhile. False when the host is shutting down.
    /// </summary>
    private async Task<bool> EnsureModelWithRetriesAsync(CancellationToken stoppingToken)
    {
        var delay = FirstRetryDelay;
        while (true)
        {
            try
            {
                await _modelDownloader.EnsureModelExists(stoppingToken);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Couldn't get the embedding model; tracks aren't analysed until it's there. Trying again in {Delay}.",
                    delay);
            }

            try
            {
                await Task.Delay(delay, _timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }

            delay = delay * 2 > MaxRetryDelay ? MaxRetryDelay : delay * 2;
        }
    }

    private async Task IntakeLoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var job in _channel.GetReader().ReadAllAsync(stoppingToken))
            {
                if (job.Reanalyse)
                    _reanalysing.AddOrUpdate(job.Track.Id, 1, (_, open) => open + 1);
                else if (!_waiting.TryAdd(job.Track.Id, 0))
                {
                    await ReportCompletedAsync(job.RequestId);
                    continue;
                }
                _queue.Writer.TryWrite(job);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            _queue.Writer.TryComplete();
        }
    }

    /// <summary>Ends a job: an "Analyse again" track counts as remaining until its last open job ends.</summary>
    private void JobEnded(EmbeddingJob job)
    {
        if (!job.Reanalyse) return;
        var id = job.Track.Id;
        if (_reanalysing.AddOrUpdate(id, 0, (_, open) => open - 1) <= 0)
            _reanalysing.TryRemove(new KeyValuePair<Guid, int>(id, 0));
    }

    /// <summary>
    /// Why no track can be analysed: the embeddings database can't store the result, or ONNX Runtime has no library
    /// for this computer (osx-x64). Null when analysis can run.
    /// </summary>
    private static string? AnalysisProblem => EmbeddingService.Unavailable ?? SoundAnalysisSupport.Unavailable;

    private async Task PrefetchLoopAsync(ChannelWriter<EmbeddingJob> writer, CancellationToken stoppingToken)
    {
        var buffer = SequentialFilePrefetcher.CreateBuffer();
        try
        {
            if (EmbeddingService.Unavailable != null)
                _logger.LogWarning("Tracks won't be analysed: {Problem}", EmbeddingService.Unavailable);
            else if (SoundAnalysisSupport.Unavailable != null)
                _logger.LogWarning("Tracks won't be analysed: {Problem} ({Reason})", SoundAnalysisSupport.Unavailable,
                    SoundAnalysisSupport.Reason);

            await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (!job.Reanalyse) _waiting.TryRemove(job.Track.Id, out _);
                // Its result couldn't be stored, so the analysis would only be repeated after a fix.
                if (AnalysisProblem != null)
                {
                    JobEnded(job);
                    continue;
                }

                Interlocked.Increment(ref _inFlight);
                var queued = false;
                var claimed = false;
                try
                {
                    if (!await ShouldAnalyseAsync(job, () => claimed = true))
                        continue;

                    await SlowDisk.Read(() =>
                    {
                        SequentialFilePrefetcher.WarmFile(job.Track.AudioFile.FilePath, buffer, stoppingToken);
                        return true;
                    }, stoppingToken);
                    await writer.WriteAsync(job, stoppingToken);
                    queued = true;
                }
                finally
                {
                    if (!queued)
                    {
                        if (claimed) _activeTrackIds.TryRemove(job.Track.Id, out _);
                        JobEnded(job);
                        if (!stoppingToken.IsCancellationRequested)
                            await ReportCompletedAsync(job.RequestId);
                        Interlocked.Decrement(ref _inFlight);
                    }
                }
            }
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private async Task DispatchLoopAsync(ChannelReader<EmbeddingJob> reader, CancellationToken stoppingToken)
    {
        var running = new List<Task>();
        try
        {
            await DispatchJobsAsync(reader, running, stoppingToken);
        }
        finally
        {
            // The host frees the models and closes the databases once this worker has ended, so it ends after its tracks.
            await Task.WhenAll(running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task DispatchJobsAsync(ChannelReader<EmbeddingJob> reader, List<Task> running, CancellationToken stoppingToken)
    {
        await foreach (var job in reader.ReadAllAsync(stoppingToken))
        {
            var semaphore = _semaphore;
            try
            {
                await semaphore.WaitAsync(stoppingToken);
            }
            catch
            {
                _activeTrackIds.TryRemove(job.Track.Id, out _);
                JobEnded(job);
                Interlocked.Decrement(ref _inFlight);
                throw;
            }

            running.RemoveAll(t => t.IsCompleted);
            running.Add(Task.Run(() => RunJobAsync(stoppingToken, job, semaphore), CancellationToken.None));
        }
    }

    private async Task<bool> ShouldAnalyseAsync(EmbeddingJob job, Action onClaimed)
    {
        var track = job.Track;
        switch (track.DurationInSeconds)
        {
            case < MinDurationSeconds:
                _logger.LogWarning("Skipping getting embeddings for track: {FilePath}, track too short.",
                    track.AudioFile.FilePath);
                return false;
            case > MaxDurationSeconds:
                _logger.LogWarning("Skipping getting embeddings for track: {FilePath}, track too long.",
                    track.AudioFile.FilePath);
                return false;
        }

        if (!_activeTrackIds.TryAdd(track.Id, 0))
        {
            _logger.LogDebug("Embedding already in flight for track {FilePath}", track.AudioFile.FilePath);
            return false;
        }
        onClaimed();

        if (!await InLibraryAsync(track.Id))
        {
            _logger.LogDebug("{FilePath} left the library while it waited", track.AudioFile.FilePath);
            return false;
        }

        if (!job.Reanalyse && await _embeddingService.HasEmbeddingAsync(track.Id))
        {
            _logger.LogDebug("Embedding already exists for track {FilePath}", track.AudioFile.FilePath);
            return false;
        }

        if (await _embeddingService.HasFailedEmbeddingAsync(track.Id))
        {
            _logger.LogDebug("Skipping previously failed embedding for track {FilePath}", track.AudioFile.FilePath);
            return false;
        }

        return true;
    }

    private async Task<bool> InLibraryAsync(Guid trackId)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CoralDbContext>().Tracks.AnyAsync(t => t.Id == trackId);
    }

    private async Task RunJobAsync(CancellationToken stoppingToken, EmbeddingJob job, SemaphoreSlim semaphore)
    {
        var track = job.Track;
        var path = track.AudioFile.FilePath;
        var sw = Stopwatch.StartNew();
        try
        {
            path = await PathNow(track);
            var analysis = await _analyser.RunAnalysis(path, track.DurationInSeconds, stoppingToken);
            // From here on a stop waits: with the embedding stored and the rest not, the track would never get its key and BPM.
            stoppingToken.ThrowIfCancellationRequested();
            // Its music folder was removed meanwhile
            if (!await InLibraryAsync(track.Id)) return;
            await _embeddingService.InsertEmbeddingAsync(track.Id, analysis.Embedding);
            await StoreFingerprintAsync(track, analysis.Fingerprint);
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
                await TrackAnalysisStore.SaveAsync(context, track.Id, analysis, _logger, CancellationToken.None);
            }

            Speed.Finished();
            _logger.LogInformation("Stored embeddings for track {FilePath} in {Time:F2}s",
                track.AudioFile.FilePath, sw.Elapsed.TotalSeconds);
        }
        catch (OperationCanceledException) when (_lifetime.ApplicationStopping.IsCancellationRequested)
        {
            // Cut short by a stop: not a failure, so the next start analyses the track. ApplicationStopping, as it ends the
            // running analysis a moment before this worker is told to stop. Any other cancellation is a failure, logged below.
        }
        catch (Exception ex)
        {
            Speed.Finished();
            _logger.LogError(ex, "Failed to get embeddings for track: {Path}", track.AudioFile.FilePath);

            try
            {
                // Not when it left the library, with its drive or its music folder: it is analysed when it is back.
                // Nor when it was renamed while it was read: the next start analyses it
                if (await InLibraryAsync(track.Id) && await PathNow(track) == path)
                    await _embeddingService.RecordFailedEmbeddingAsync(track.Id, ex.Message);
            }
            catch (Exception recordEx)
            {
                _logger.LogError(recordEx, "Failed to record embedding failure for track: {Path}", track.AudioFile.FilePath);
            }
        }
        finally
        {
            _activeTrackIds.TryRemove(track.Id, out _);
            JobEnded(job);
            semaphore.Release();
            if (!stoppingToken.IsCancellationRequested)
                await ReportCompletedAsync(job.RequestId);
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>The track's file as the library has it now: it can be renamed while the job waits.</summary>
    private async Task<string> PathNow(Coral.Database.Models.Track track)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CoralDbContext>().Tracks
            .Where(t => t.Id == track.Id).Select(t => t.AudioFile.FilePath).FirstOrDefaultAsync() ?? track.AudioFile.FilePath;
    }

    /// <summary>
    /// Stores the chroma fingerprint. A failure is only logged: the track still has its embedding, and
    /// <see cref="FingerprintWorker"/> makes the fingerprint again later.
    /// </summary>
    private async Task StoreFingerprintAsync(Coral.Database.Models.Track track, ChromaFingerprint? fingerprint)
    {
        if (fingerprint == null) return;
        try
        {
            await _embeddingService.InsertFingerprintAsync(track.Id, fingerprint);
            _learning.Speed.Finished();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Couldn't store the fingerprint of {Path}", track.AudioFile.FilePath);
        }
    }

    private async Task ReportCompletedAsync(Guid? requestId)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var reporter = scope.ServiceProvider.GetRequiredService<IScanReporter>();
        await reporter.ReportEmbeddingCompleted(requestId);
    }
}