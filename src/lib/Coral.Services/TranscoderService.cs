using System.Collections.Concurrent;
using System.Collections.Frozen;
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

    /// <summary>Where the file of this request is, or will be. Null: no encoder makes it.</summary>
    string? FilePathOf(TranscodingJobRequest request);

    /// <summary>The job's place in the queue (1 = next), or null when it isn't waiting.</summary>
    int? QueuePosition(Guid id);

    /// <summary>
    /// The owner no longer needs the job's output. Cancels the job when nobody else does.
    /// The job is cancelled by the time the task completes.
    /// </summary>
    Task Release(Guid jobId, Guid owner);

    /// <summary>A client fetched the job's output (an HLS playlist or segment).</summary>
    void MarkAccessed(Guid jobId);
}

/// <summary>
/// Runs transcodes on a fixed pool of workers: Transcoding:MaxConcurrentJobs, and at least one per CPU thread.
/// Two channels, first in first out within each: workers always take playback work before background work.
/// A job that's cancelled or moved to the playback lane stays in its old channel and is skipped when read:
/// workers only run jobs still Queued.
///
/// One loop (<see cref="RunLoop"/>) owns the job state: the key map, the queue order, and every job's Status, Priority,
/// QueueSequence, Owners, Pinned and LastAccessedAt. Callers and workers send it messages and await its answers, so each
/// check-and-set is a plain if, and no lock is needed.
/// </summary>
public class TranscoderService : ITranscoderService, IDisposable
{
    /// <summary>Two requests with the same key produce the same output.</summary>
    /// <param name="SourceWrittenAt">The source file's modified time: a replaced file keeps its track, and is made again.</param>
    private record JobKey(Guid TrackId, long SourceWrittenAt, OutputFormat Format, TranscodeOutput Output, HlsSegmentType SegmentType, int? Bitrate, int Start, Guid? Conversion, bool ForSharedAlbum);

    // Messages to the state loop. Answers complete asynchronously, so a caller's code never runs on the loop.
    private abstract record Message;
    private sealed record StartMessage(JobKey Key, IEncoder Encoder, TranscodingJobRequest Request, TranscodePriority Priority, Guid? Owner) : Message
    {
        public TaskCompletionSource<TranscodingJob> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed record ReleaseMessage(Guid JobId, Guid Owner) : Message
    {
        public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    /// <summary>A worker read the job from a lane: may it run it?</summary>
    private sealed record ClaimMessage(TranscodingJob Job) : Message
    {
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    /// <summary>A worker's job ended. Exception is set when it failed.</summary>
    private sealed record FinishedMessage(TranscodingJob Job, TranscodeStatus Status, Exception? Exception) : Message;
    private sealed record AccessedMessage(Guid JobId) : Message;
    private sealed record SweepMessage : Message;
    private sealed record ShutdownMessage : Message;

    /// <summary>The queued jobs' places, published by the loop after each change so QueuePosition reads one moment.</summary>
    private sealed class QueueSnapshot
    {
        private readonly QueueEntry[] _entries;
        // sorted on first read; two readers may both sort it, which is harmless
        private readonly Lazy<FrozenDictionary<Guid, int>> _positions;

        public QueueSnapshot(IReadOnlyCollection<TranscodingJob> queued)
        {
            _entries = queued.Select(j => new QueueEntry(j.Id, j.Priority, j.QueueSequence)).ToArray();
            _positions = new Lazy<FrozenDictionary<Guid, int>>(Positions, LazyThreadSafetyMode.PublicationOnly);
        }

        public static readonly QueueSnapshot Empty = new([]);

        public int? Position(Guid id) => _positions.Value.TryGetValue(id, out var position) ? position : null;

        /// <summary>1 = next: the order workers take jobs in, playback first, then by when they joined their lane.</summary>
        private FrozenDictionary<Guid, int> Positions() => _entries
            .OrderBy(e => e.Priority)
            .ThenBy(e => e.QueueSequence)
            .Select((e, index) => new KeyValuePair<Guid, int>(e.Id, index + 1))
            .ToFrozenDictionary();
    }

    private record QueueEntry(Guid Id, TranscodePriority Priority, long QueueSequence);

    private readonly IEncoderFactory _encoderFactory;
    private readonly ILogger<TranscoderService> _logger;
    private readonly TranscodingSettings _settings;
    private readonly string _transcodeDirectory;

    // Written only by the loop; GetJob reads it from any thread.
    private readonly ConcurrentDictionary<Guid, TranscodingJob> _jobs = new();
    private readonly Channel<TranscodingJob> _playback = Channel.CreateUnbounded<TranscodingJob>();
    private readonly Channel<TranscodingJob> _background = Channel.CreateUnbounded<TranscodingJob>();
    private readonly Channel<Message> _messages = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true });

    // The loop's own state: nobody else reads or writes these.
    private readonly Dictionary<JobKey, TranscodingJob> _jobsByKey = new();
    private readonly HashSet<TranscodingJob> _queued = new();
    private long _queueSequence;
    private bool _stopping;

    private volatile QueueSnapshot _queueSnapshot = QueueSnapshot.Empty;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Timer _abandonedStreamSweep;
    private readonly Task[] _workers;

    public TranscoderService(IEncoderFactory encoderFactory, ILogger<TranscoderService> logger, IOptions<ServerConfiguration> config)
        : this(encoderFactory, logger, config, WorkerCount(config.Value.Transcoding.MaxConcurrentJobs, Environment.ProcessorCount))
    {
    }

    /// <summary>For tests of the queue, which need fewer workers than the machine has threads.</summary>
    internal TranscoderService(IEncoderFactory encoderFactory, ILogger<TranscoderService> logger, IOptions<ServerConfiguration> config, int workers)
    {
        _encoderFactory = encoderFactory;
        _logger = logger;
        _settings = config.Value.Transcoding;
        _transcodeDirectory = config.Value.Paths.TranscodeDirectory;

        DeleteConversions();
        _ = Task.Run(RunLoop);
        _workers = Enumerable.Range(0, workers).Select(_ => Task.Run(RunWorker)).ToArray();
        _logger.LogInformation("Transcoder started with {Workers} workers", workers);

        var sweepInterval = TimeSpan.FromSeconds(Math.Max(1, _settings.AbandonedStreamSeconds / 4.0));
        _abandonedStreamSweep = new Timer(_ => _messages.Writer.TryWrite(new SweepMessage()), null, sweepInterval, sweepInterval);
    }

    /// <summary>Convert's files in the transcode directory: deleted once they are sent.</summary>
    public const string ConversionPrefix = "convert-";

    /// <summary>The files made in advance for shared albums.</summary>
    public const string SharedPrefix = "shared-";

    /// <summary>What a crash left of them.</summary>
    private void DeleteConversions()
    {
        try
        {
            foreach (var file in Directory.Exists(_transcodeDirectory)
                         ? Directory.GetFiles(_transcodeDirectory, ConversionPrefix + "*") : [])
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't delete old conversions");
        }
    }

    /// <summary>Never fewer than the CPU's threads: config files written with an older default hold a lower number.</summary>
    internal static int WorkerCount(int configured, int processorCount) => Math.Max(configured, processorCount);

    public TranscodingJob? GetJob(Guid id) => _jobs.GetValueOrDefault(id);

    public string? FilePathOf(TranscodingJobRequest request) =>
        _encoderFactory.GetEncoder(request.Format) is { } encoder ? FilePathOf(encoder, request) : null;

    public async Task<TranscodingJob> StartJob(TranscodingJobRequest request, TranscodePriority priority, Guid? owner = null)
    {
        var encoder = _encoderFactory.GetEncoder(request.Format);
        if (encoder == null || !encoder.EnsureEncoderExists())
        {
            throw new EncoderUnavailableException(request.Format, _encoderFactory.GetPrograms(request.Format));
        }

        var key = new JobKey(
            request.SourceTrack.Id,
            File.GetLastWriteTimeUtc(request.SourceTrack.AudioFile.FilePath).Ticks,
            request.Format,
            request.Output,
            request.Output == TranscodeOutput.Hls ? request.SegmentType : HlsSegmentType.Fmp4,
            request.Bitrate,
            request.Start,
            request.Conversion?.Id,
            request.ForSharedAlbum);

        var message = new StartMessage(key, encoder, request, priority, owner);
        Send(message);
        var job = await message.Answer.Task;

        if (request.Output == TranscodeOutput.Hls)
        {
            await WaitForPlaylist(job);
        }

        return job;
    }

    public int? QueuePosition(Guid id) => _queueSnapshot.Position(id);

    public Task Release(Guid jobId, Guid owner)
    {
        var message = new ReleaseMessage(jobId, owner);
        Send(message);
        return message.Answer.Task;
    }

    public void MarkAccessed(Guid jobId)
    {
        // after shutdown there's nothing left to keep alive
        _messages.Writer.TryWrite(new AccessedMessage(jobId));
    }

    private void Send(Message message)
    {
        if (!_messages.Writer.TryWrite(message))
        {
            throw new ObjectDisposedException(nameof(TranscoderService));
        }
    }

    /// <summary>
    /// Owns the job state and handles one message at a time. A message that throws fails only its own sender.
    /// Ends after shutdown, once every worker has exited and every message sent before then is answered.
    /// </summary>
    private async Task RunLoop()
    {
        await foreach (var message in _messages.Reader.ReadAllAsync())
        {
            try
            {
                Handle(message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Transcoder message {Message} failed", message.GetType().Name);
                switch (message)
                {
                    case StartMessage start: start.Answer.TrySetException(ex); break;
                    case ReleaseMessage release: release.Answer.TrySetException(ex); break;
                    case ClaimMessage claim: claim.Answer.TrySetResult(false); break;
                }
            }
        }
    }

    private void Handle(Message message)
    {
        switch (message)
        {
            case StartMessage start:
                start.Answer.TrySetResult(HandleStart(start));
                break;
            case ReleaseMessage release:
                HandleRelease(release);
                release.Answer.TrySetResult();
                break;
            case ClaimMessage claim:
                claim.Answer.TrySetResult(HandleClaim(claim.Job));
                break;
            case FinishedMessage finished:
                HandleFinished(finished);
                break;
            case AccessedMessage accessed:
                if (_jobs.TryGetValue(accessed.JobId, out var job))
                {
                    job.LastAccessedAt = DateTime.UtcNow;
                }
                break;
            case SweepMessage:
                StopAbandonedStreams();
                break;
            case ShutdownMessage:
                HandleShutdown();
                break;
        }
    }

    private TranscodingJob HandleStart(StartMessage start)
    {
        if (_stopping)
        {
            throw new ObjectDisposedException(nameof(TranscoderService));
        }

        // The whole track is better than a part of it, when it is there
        if (start.Key.Start > 0 && _jobsByKey.TryGetValue(start.Key with { Start = 0 }, out var whole) &&
            whole.Status == TranscodeStatus.Completed && IsReusable(whole))
        {
            whole.Pinned |= start.Owner == null;
            return whole;
        }

        if (!_jobsByKey.TryGetValue(start.Key, out var job) || !IsReusable(job))
        {
            // creating can throw; the maps only change after it worked
            job = start.Request.Output == TranscodeOutput.Hls
                ? CreateHlsJob(start.Encoder, start.Request)
                : CreateFileJob(start.Encoder, start.Request);
            _jobsByKey[start.Key] = job;
            _jobs[job.Id] = job;
            if (job.Status == TranscodeStatus.Queued)
            {
                Enqueue(job, start.Priority);
            }
        }
        else if (start.Priority == TranscodePriority.Playback && job is { Status: TranscodeStatus.Queued, Priority: TranscodePriority.Background })
        {
            // someone wants to play a file a sync job is waiting for: it joins the end of the playback lane
            Enqueue(job, TranscodePriority.Playback);
        }

        if (start.Owner != null)
        {
            job.Owners.Add(start.Owner.Value);
        }
        else
        {
            job.Pinned = true;
        }

        return job;
    }

    private void HandleRelease(ReleaseMessage release)
    {
        if (!_jobs.TryGetValue(release.JobId, out var job) || !job.Owners.Remove(release.Owner))
        {
            return;
        }

        if (job.Owners.Count == 0 && !job.Pinned)
        {
            Cancel(job, "Nobody needs this file any more.");
            // A conversion never comes back: nothing asks for this job again
            if (job.Request.Conversion != null)
            {
                _jobs.TryRemove(job.Id, out _);
                _jobsByKey.Remove(_jobsByKey.First(j => j.Value == job).Key);
            }
        }
    }

    private bool HandleClaim(TranscodingJob job)
    {
        // cancelled while it waited, or already taken from the other lane after moving to playback
        if (_stopping || job.Status != TranscodeStatus.Queued)
        {
            return false;
        }

        job.Status = TranscodeStatus.Running;
        job.LastAccessedAt = DateTime.UtcNow;
        Dequeued(job);
        return true;
    }

    private void HandleFinished(FinishedMessage finished)
    {
        var job = finished.Job;
        job.Status = finished.Status;
        switch (finished.Status)
        {
            case TranscodeStatus.Completed:
                job.CompletionSource.TrySetResult();
                break;
            case TranscodeStatus.Cancelled:
                job.CompletionSource.TrySetCanceled();
                break;
            default:
                job.Error = finished.Exception?.Message;
                job.CompletionSource.TrySetException(finished.Exception ?? new ApplicationException("the transcode failed."));
                break;
        }
    }

    /// <summary>
    /// Stops the running encoders and refuses new work. Messages keep being answered until every worker has exited
    /// (each sends its last Finished first); then the channel closes and the loop ends.
    /// </summary>
    private void HandleShutdown()
    {
        _stopping = true;
        foreach (var job in _jobs.Values.Where(j => j.Status == TranscodeStatus.Running))
        {
            job.Cancellation.Cancel();
        }
        _ = Task.WhenAll(_workers).ContinueWith(_ => _messages.Writer.TryComplete(), TaskScheduler.Default);
    }

    private void Enqueue(TranscodingJob job, TranscodePriority priority)
    {
        job.Priority = priority;
        job.QueueSequence = ++_queueSequence;
        _queued.Add(job);
        PublishQueue();
        (priority == TranscodePriority.Playback ? _playback : _background).Writer.TryWrite(job);
    }

    private void Dequeued(TranscodingJob job)
    {
        if (_queued.Remove(job))
        {
            PublishQueue();
        }
    }

    private void PublishQueue() => _queueSnapshot = new QueueSnapshot(_queued);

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

    private string FilePathOf(IEncoder encoder, TranscodingJobRequest request)
    {
        var source = new FileInfo(request.SourceTrack.AudioFile.FilePath);
        var bitrate = request.Bitrate != null ? $"-{request.Bitrate}" : "";
        var extension = encoder.FileExtension(request);
        // Named after what it holds, so a file made before a restart is found again;
        // the source's modification time makes an edited source transcode again.
        return Path.Combine(
            _transcodeDirectory, request.Conversion is { } conversion
            ? $"{ConversionPrefix}{conversion.Id:N}.{extension}"
            : $"{(request.ForSharedAlbum ? SharedPrefix : "")}{request.SourceTrack.Id}-{request.Format.ToString().ToLowerInvariant()}{bitrate}-{source.LastWriteTimeUtc.Ticks}.{extension}");
    }

    private TranscodingJob CreateFileJob(IEncoder encoder, TranscodingJobRequest request)
    {
        var resultPath = FilePathOf(encoder, request);
        // The encoder writes a partial file that's moved into place when complete,
        // so a half-written file is never served. Keep the extension: FFmpeg picks the muxer from it.
        var job = new TranscodingJob
        {
            Request = request,
            OutputDirectory = _transcodeDirectory,
            OutputFile = $"{Guid.NewGuid()}.partial.{encoder.FileExtension(request)}",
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

            var claim = new ClaimMessage(job);
            // the channel stays open until every worker has exited, so this is always answered
            _messages.Writer.TryWrite(claim);
            if (await claim.Answer.Task)
            {
                await Execute(job);
            }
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

    private void Cancel(TranscodingJob job, string reason)
    {
        if (job.Status == TranscodeStatus.Queued)
        {
            // stays in its channel; the worker that reads it skips it
            job.Status = TranscodeStatus.Cancelled;
            job.Error = reason;
            Dequeued(job);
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

    /// <summary>
    /// Runs the job's encoder, then cleans up and tells the loop how it ended. The loop records the status and then
    /// completes the job, so a caller that awaits Completion sees the status and no partial file.
    /// </summary>
    private async Task Execute(TranscodingJob job)
    {
        var errors = new StringBuilder();
        var command = job.TranscodingCommand!.WithStandardErrorPipe(PipeTarget.ToStringBuilder(errors));
        if (job.PipeCommand != null)
        {
            command |= job.PipeCommand.WithStandardErrorPipe(PipeTarget.ToStringBuilder(errors));
        }

        var partialFile = Path.Combine(job.OutputDirectory, job.OutputFile);
        FinishedMessage finished;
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
                // Clients get a fixed message; this one is for the log
                throw new ApplicationException(
                    $"the transcoder exited with code {result.ExitCode}; the server log has details.");
            }

            if (job.Request.Output == TranscodeOutput.File)
            {
                File.Move(partialFile, job.ResultPath, overwrite: true);
            }

            finished = new FinishedMessage(job, TranscodeStatus.Completed, null);
            _logger.LogInformation("Transcode {JobId} ({Format}, {Output}) of {FilePath} completed",
                job.Id, job.Request.Format, job.Request.Output, job.Request.SourceTrack.AudioFile.FilePath);
        }
        catch (OperationCanceledException)
        {
            finished = new FinishedMessage(job, TranscodeStatus.Cancelled, null);
            _logger.LogInformation("Transcode {JobId} stopped: {Reason}", job.Id, job.Error);
            if (job.Request.Output == TranscodeOutput.Hls)
            {
                TryDeleteDirectory(job.OutputDirectory);
            }
        }
        catch (Exception ex)
        {
            finished = new FinishedMessage(job, TranscodeStatus.Failed, ex);
            _logger.LogError(ex, "Transcode {JobId} ({Format}, {Output}) of {FilePath} failed",
                job.Id, job.Request.Format, job.Request.Output, job.Request.SourceTrack.AudioFile.FilePath);
        }

        try
        {
            if (job.Request.Output == TranscodeOutput.File && File.Exists(partialFile))
            {
                File.Delete(partialFile);
            }
        }
        finally
        {
            // the channel stays open until every worker has exited, so this always arrives
            _messages.Writer.TryWrite(finished);
        }
    }

    /// <summary>Stops stream encodes nobody has fetched from for Transcoding:AbandonedStreamSeconds.</summary>
    private void StopAbandonedStreams()
    {
        var cutoff = DateTime.UtcNow.AddSeconds(-_settings.AbandonedStreamSeconds);
        foreach (var job in _jobs.Values)
        {
            if (job is { Status: TranscodeStatus.Running, Request.Output: TranscodeOutput.Hls }
                && job.LastAccessedAt < cutoff)
            {
                Cancel(job, $"Nobody fetched the stream for {_settings.AbandonedStreamSeconds} seconds.");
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

    /// <summary>Stops the workers and the encoders. StartJob and Release throw ObjectDisposedException from now on.</summary>
    public void Dispose()
    {
        _abandonedStreamSweep.Dispose();
        _shutdown.Cancel();
        _messages.Writer.TryWrite(new ShutdownMessage());
    }
}
