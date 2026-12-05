using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using CliWrap;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Dto.EncodingModels;
using Coral.Encoders;
using Coral.Encoders.EncodingModels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Coral.Services;

public interface ITranscoderService
{
    /// <summary>
    /// Queues the job for a request, or returns the job already making the same output.
    /// HLS: returns once the playlist exists. File: returns at once; await the job's Completion for the file.
    /// </summary>
    /// <param name="request">What to make.</param>
    /// <param name="priority">Playback goes ahead of background work.</param>
    /// <param name="owner">The sync job that wants the output; it can let go with Release.
    /// Null when something else needs it (a stream, a file being fetched): the job is then pinned.</param>
    Task<TranscodingJob> StartJob(TranscodingJobRequest request, TranscodePriority priority, Guid? owner = null);

    TranscodingJob? GetJob(Guid id);

    /// <summary>The job's place in the queue (1 = next), or null when it isn't waiting.</summary>
    int? QueuePosition(Guid id);

    /// <summary>The owner no longer needs the job's output. Cancels the job when nobody else does.</summary>
    void Release(Guid jobId, Guid owner);

    /// <summary>A client fetched the job's output (an HLS playlist or segment).</summary>
    void MarkAccessed(Guid jobId);
}

/// <summary>
/// Runs transcodes on a fixed pool of workers (Transcoding:MaxConcurrentJobs).
/// Two channels, first in first out within each: workers always take playback work before background work.
/// A job that's cancelled or moved to the playback lane stays in its old channel and is skipped when read:
/// workers only run jobs still Queued.
/// </summary>
public class TranscoderService : ITranscoderService, IDisposable
{
    /// <summary>Two requests with the same key produce the same output.</summary>
    private record JobKey(Guid TrackId, OutputFormat Format, TranscodeOutput Output, HlsSegmentType SegmentType, int? Bitrate);

    private readonly IEncoderFactory _encoderFactory;
    private readonly ILogger<TranscoderService> _logger;
    private readonly TranscodingSettings _settings;

    private readonly ConcurrentDictionary<Guid, TranscodingJob> _jobs = new();
    private readonly Dictionary<JobKey, TranscodingJob> _jobsByKey = new();
    private readonly Channel<TranscodingJob> _playback = Channel.CreateUnbounded<TranscodingJob>();
    private readonly Channel<TranscodingJob> _background = Channel.CreateUnbounded<TranscodingJob>();
    private long _queueSequence;

    // Guards _jobsByKey and every job's Status, Priority, QueueSequence, Owners and Pinned.
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Timer _abandonedStreamSweep;

    public TranscoderService(IEncoderFactory encoderFactory, ILogger<TranscoderService> logger, IOptions<ServerConfiguration> config)
    {
        _encoderFactory = encoderFactory;
        _logger = logger;
        _settings = config.Value.Transcoding;

        var workers = Math.Max(1, _settings.MaxConcurrentJobs);
        for (var i = 0; i < workers; i++)
        {
            _ = Task.Run(RunWorker);
        }
        _logger.LogInformation("Transcoder started with {Workers} workers", workers);

        var sweepInterval = TimeSpan.FromSeconds(Math.Max(1, _settings.AbandonedStreamSeconds / 4.0));
        _abandonedStreamSweep = new Timer(_ => StopAbandonedStreams(), null, sweepInterval, sweepInterval);
    }

    public TranscodingJob? GetJob(Guid id) => _jobs.GetValueOrDefault(id);

    public async Task<TranscodingJob> StartJob(TranscodingJobRequest request, TranscodePriority priority, Guid? owner = null)
    {
        var encoder = _encoderFactory.GetEncoder(request.Format);
        if (encoder == null || !encoder.EnsureEncoderExists())
        {
            throw new EncoderUnavailableException(request.Format, _encoderFactory.GetPrograms(request.Format));
        }

        var key = new JobKey(
            request.SourceTrack.Id,
            request.Format,
            request.Output,
            request.Output == TranscodeOutput.Hls ? request.SegmentType : HlsSegmentType.Fmp4,
            request.Bitrate);

        TranscodingJob job;
        lock (_lock)
        {
            if (!_jobsByKey.TryGetValue(key, out job!) || !IsReusable(job))
            {
                job = request.Output == TranscodeOutput.Hls
                    ? CreateHlsJob(encoder, request)
                    : CreateFileJob(encoder, request);
                _jobsByKey[key] = job;
                _jobs[job.Id] = job;
                if (job.Status == TranscodeStatus.Queued)
                {
                    EnqueueLocked(job, priority);
                }
            }
            else if (priority == TranscodePriority.Playback && job is { Status: TranscodeStatus.Queued, Priority: TranscodePriority.Background })
            {
                // someone wants to play a file a sync job is waiting for: it joins the end of the playback lane
                EnqueueLocked(job, TranscodePriority.Playback);
            }

            if (owner != null)
            {
                job.Owners.Add(owner.Value);
            }
            else
            {
                job.Pinned = true;
            }
        }

        if (request.Output == TranscodeOutput.Hls)
        {
            await WaitForPlaylist(job);
        }

        return job;
    }

    public int? QueuePosition(Guid id)
    {
        lock (_lock)
        {
            if (!_jobs.TryGetValue(id, out var job) || job.Status != TranscodeStatus.Queued)
            {
                return null;
            }

            // every queued job a worker would take first
            return 1 + _jobs.Values.Count(other =>
                other.Status == TranscodeStatus.Queued
                && other != job
                && (other.Priority < job.Priority
                    || (other.Priority == job.Priority && other.QueueSequence < job.QueueSequence)));
        }
    }

    public void Release(Guid jobId, Guid owner)
    {
        lock (_lock)
        {
            if (!_jobs.TryGetValue(jobId, out var job) || !job.Owners.Remove(owner))
            {
                return;
            }

            if (job.Owners.Count == 0 && !job.Pinned)
            {
                CancelLocked(job, "No sync job needs this file any more.");
            }
        }
    }

    public void MarkAccessed(Guid jobId)
    {
        if (_jobs.TryGetValue(jobId, out var job))
        {
            job.LastAccessedAt = DateTime.UtcNow;
        }
    }

    private void EnqueueLocked(TranscodingJob job, TranscodePriority priority)
    {
        job.Priority = priority;
        job.QueueSequence = ++_queueSequence;
        (priority == TranscodePriority.Playback ? _playback : _background).Writer.TryWrite(job);
    }

    private static bool IsReusable(TranscodingJob job) => job.Status switch
    {
        TranscodeStatus.Failed or TranscodeStatus.Cancelled => false,
        // the cached file may have been cleaned up since
        TranscodeStatus.Completed => File.Exists(job.ResultPath),
        _ => true,
    };

    private static TranscodingJob CreateHlsJob(IEncoder encoder, TranscodingJobRequest request)
    {
        var id = Guid.NewGuid();
        var directory = Path.Combine(ApplicationConfiguration.HLSDirectory, id.ToString());
        Directory.CreateDirectory(directory);
        var job = new TranscodingJob
        {
            // the HLS endpoint finds the files by job id
            Id = id,
            Request = request,
            OutputDirectory = directory,
            OutputFile = "playlist.m3u8",
            ResultPath = Path.Combine(directory, "playlist.m3u8"),
        };
        encoder.ConfigureCommands(job);
        return job;
    }

    private static TranscodingJob CreateFileJob(IEncoder encoder, TranscodingJobRequest request)
    {
        var source = new FileInfo(request.SourceTrack.AudioFile.FilePath);
        var bitrate = request.Bitrate != null ? $"-{request.Bitrate}" : "";
        var extension = encoder.FileExtension(request);
        // Named after what it holds, so a file made before a restart is found again;
        // the source's modification time makes an edited source transcode again.
        var resultPath = Path.Combine(
            ApplicationConfiguration.TranscodeDirectory,
            $"{request.SourceTrack.Id}-{request.Format.ToString().ToLowerInvariant()}{bitrate}-{source.LastWriteTimeUtc.Ticks}.{extension}");

        // The encoder writes a partial file that's moved into place when complete,
        // so a half-written file is never served. Keep the extension: FFmpeg picks the muxer from it.
        var job = new TranscodingJob
        {
            Request = request,
            OutputDirectory = ApplicationConfiguration.TranscodeDirectory,
            OutputFile = $"{Guid.NewGuid()}.partial.{extension}",
            ResultPath = resultPath,
        };

        if (File.Exists(resultPath))
        {
            job.Status = TranscodeStatus.Completed;
            job.CompletionSource.SetResult();
            return job;
        }

        Directory.CreateDirectory(job.OutputDirectory);
        encoder.ConfigureCommands(job);
        return job;
    }

    private async Task RunWorker()
    {
        var waits = new LaneWaits();
        while (true)
        {
            TranscodingJob job;
            try
            {
                job = await NextJob(waits, _shutdown.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            lock (_lock)
            {
                // cancelled while it waited, or already taken from the other lane after moving to playback
                if (job.Status != TranscodeStatus.Queued)
                {
                    continue;
                }
                job.Status = TranscodeStatus.Running;
                job.LastAccessedAt = DateTime.UtcNow;
            }

            await Execute(job);
        }
    }

    /// <summary>
    /// A worker's pending waits on each channel. A wait that didn't fire is kept for the next round
    /// rather than registering another one, so waits don't pile up on an idle lane.
    /// </summary>
    private class LaneWaits
    {
        public Task<bool>? Playback;
        public Task<bool>? Background;
    }

    /// <summary>The next job: playback first, background when playback is empty.</summary>
    private async Task<TranscodingJob> NextJob(LaneWaits waits, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_playback.Reader.TryRead(out var job) || _background.Reader.TryRead(out job))
            {
                return job;
            }

            if (waits.Playback is null or { IsCompleted: true })
            {
                waits.Playback = _playback.Reader.WaitToReadAsync(cancellationToken).AsTask();
            }
            if (waits.Background is null or { IsCompleted: true })
            {
                waits.Background = _background.Reader.WaitToReadAsync(cancellationToken).AsTask();
            }
            await Task.WhenAny(waits.Playback, waits.Background);
        }
    }

    private void CancelLocked(TranscodingJob job, string reason)
    {
        if (job.Status == TranscodeStatus.Queued)
        {
            // stays in its channel; the worker that reads it skips it
            job.Status = TranscodeStatus.Cancelled;
            job.Error = reason;
            job.CompletionSource.TrySetCanceled();
            _logger.LogInformation("Transcode {JobId} cancelled before it started: {Reason}", job.Id, reason);
        }
        else if (job.Status == TranscodeStatus.Running)
        {
            // Execute sees the cancellation, kills the encoder and records the status
            job.Error = reason;
            job.Cancellation.Cancel();
        }
    }

    private async Task Execute(TranscodingJob job)
    {
        var errors = new StringBuilder();
        var command = job.TranscodingCommand!.WithStandardErrorPipe(PipeTarget.ToStringBuilder(errors));
        if (job.PipeCommand != null)
        {
            command |= job.PipeCommand.WithStandardErrorPipe(PipeTarget.ToStringBuilder(errors));
        }

        var partialFile = Path.Combine(job.OutputDirectory, job.OutputFile);
        try
        {
            var result = await command
                .WithValidation(CommandResultValidation.None)
                .ExecuteAsync(job.Cancellation.Token);
            if (result.ExitCode != 0)
            {
                // FFmpeg's output is for the log; clients get the exit code only
                _logger.LogError("Transcode {JobId} of {FilePath} exited with code {ExitCode}: {Output}",
                    job.Id, job.Request.SourceTrack.AudioFile.FilePath, result.ExitCode, errors.ToString().Trim());
                // Controllers prefix it ("Couldn't start the stream: …")
                throw new ApplicationException(
                    $"the transcoder exited with code {result.ExitCode}; the server log has details.");
            }

            if (job.Request.Output == TranscodeOutput.File)
            {
                File.Move(partialFile, job.ResultPath, overwrite: true);
            }

            lock (_lock)
            {
                job.Status = TranscodeStatus.Completed;
            }
            job.CompletionSource.TrySetResult();
            _logger.LogInformation("Transcode {JobId} ({Format}, {Output}) of {FilePath} completed",
                job.Id, job.Request.Format, job.Request.Output, job.Request.SourceTrack.AudioFile.FilePath);
        }
        catch (OperationCanceledException)
        {
            lock (_lock)
            {
                job.Status = TranscodeStatus.Cancelled;
            }
            job.CompletionSource.TrySetCanceled();
            _logger.LogInformation("Transcode {JobId} stopped: {Reason}", job.Id, job.Error);
            if (job.Request.Output == TranscodeOutput.Hls)
            {
                TryDeleteDirectory(job.OutputDirectory);
            }
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                job.Status = TranscodeStatus.Failed;
                job.Error = ex.Message;
            }
            job.CompletionSource.TrySetException(ex);
            _logger.LogError(ex, "Transcode {JobId} ({Format}, {Output}) of {FilePath} failed",
                job.Id, job.Request.Format, job.Request.Output, job.Request.SourceTrack.AudioFile.FilePath);
        }
        finally
        {
            if (job.Request.Output == TranscodeOutput.File && File.Exists(partialFile))
            {
                File.Delete(partialFile);
            }
        }
    }

    /// <summary>Stops stream encodes nobody has fetched from for Transcoding:AbandonedStreamSeconds.</summary>
    private void StopAbandonedStreams()
    {
        var cutoff = DateTime.UtcNow.AddSeconds(-_settings.AbandonedStreamSeconds);
        lock (_lock)
        {
            foreach (var job in _jobs.Values)
            {
                if (job is { Status: TranscodeStatus.Running, Request.Output: TranscodeOutput.Hls }
                    && job.LastAccessedAt < cutoff)
                {
                    CancelLocked(job, $"Nobody fetched the stream for {_settings.AbandonedStreamSeconds} seconds.");
                }
            }
        }
    }

    private void TryDeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't delete {Directory}", directory);
        }
    }

    private static async Task WaitForPlaylist(TranscodingJob job)
    {
        while (true)
        {
            if (job.Status is TranscodeStatus.Failed or TranscodeStatus.Cancelled)
            {
                throw new ApplicationException(job.Status == TranscodeStatus.Failed
                    ? job.Error ?? "the transcode failed."
                    : $"the transcode was stopped ({job.Error ?? "no reason given"}).");
            }

            if (File.Exists(job.ResultPath))
            {
                try
                {
                    await using var stream = File.Open(job.ResultPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    if (stream.Length > 0)
                    {
                        return;
                    }
                }
                catch (IOException)
                {
                    // being written; try again
                }
            }

            await Task.Delay(20);
        }
    }

    public void Dispose()
    {
        _abandonedStreamSweep.Dispose();
        _shutdown.Cancel();
        foreach (var job in _jobs.Values.Where(j => j.Status == TranscodeStatus.Running))
        {
            job.Cancellation.Cancel();
        }
    }
}
