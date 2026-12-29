using System.Collections.Concurrent;
using CliWrap;
using Coral.Configuration;
using Coral.Configuration.Models;
using Coral.Database.Models;
using Coral.Dto.EncodingModels;
using Coral.Encoders;
using Coral.Encoders.EncodingModels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The transcoder's guarantees when requests race: shared jobs, the playback lane, owners and cancelling.
/// The fake encoder runs <c>sort</c> and the test decides when each job starts writing and when it ends,
/// so nothing here waits on time. Needs no FFmpeg; writes to the test run's scratch data folder.
/// </summary>
public class TranscoderServiceConcurrencyTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    /// <summary>Each test's own: a new service deletes the conversions it finds in its folder.</summary>
    private readonly string _data = Path.Combine(ApplicationConfiguration.AppData, $"transcoder-{Guid.NewGuid():N}");
    private readonly List<TranscoderService> _services = new();

    public TranscoderServiceConcurrencyTests()
    {
        Directory.CreateDirectory(ApplicationConfiguration.HLSDirectory);
    }

    public void Dispose()
    {
        foreach (var service in _services)
        {
            service.Dispose();
        }
    }

    /// <summary>One job's controls: when its command started, and when it may end.</summary>
    private class JobGate
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Starts;
    }

    /// <summary>
    /// An encoder the test drives. Its command is <c>sort</c> (Windows, macOS and Linux all have it) writing the job's
    /// output file; sort's input is held open until the test finishes the job, and cancelling kills sort as it would
    /// kill FFmpeg.
    /// </summary>
    private class GateEncoder : IEncoder
    {
        private readonly ConcurrentDictionary<Guid, JobGate> _gates = new();
        private int _configures;
        private int _failNextConfigure;

        /// <summary>When set, ConfigureCommands signals Configuring and blocks until the gate opens.</summary>
        public TaskCompletionSource? ConfigureGate;
        public readonly TaskCompletionSource Configuring = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Configures => Volatile.Read(ref _configures);
        public void FailNextConfigure() => Volatile.Write(ref _failNextConfigure, 1);

        public JobGate Gate(Guid jobId) => _gates.GetOrAdd(jobId, _ => new JobGate());

        public string ExecutableName => "sort";
        public string FileExtension(TranscodingJobRequest request) => "bin";
        public bool EnsureEncoderExists() => true;

        public void ConfigureCommands(TranscodingJob job)
        {
            Interlocked.Increment(ref _configures);
            if (Interlocked.Exchange(ref _failNextConfigure, 0) == 1)
            {
                throw new InvalidOperationException("configure failed");
            }
            if (ConfigureGate != null)
            {
                Configuring.TrySetResult();
                ConfigureGate.Task.Wait(Timeout);
            }

            var gate = Gate(job.Id);
            job.TranscodingCommand = Cli.Wrap("sort")
                .WithStandardInputPipe(PipeSource.Create(async (stream, ct) =>
                {
                    Interlocked.Increment(ref gate.Starts);
                    gate.Started.TrySetResult();
                    await gate.Finish.Task.WaitAsync(ct);
                    await stream.WriteAsync("x"u8.ToArray(), ct);
                }))
                .WithStandardOutputPipe(PipeTarget.ToFile(Path.Combine(job.OutputDirectory, job.OutputFile)));
        }
    }

    private TranscoderService CreateService(GateEncoder encoder, int workers = 1)
    {
        var factory = Substitute.For<IEncoderFactory>();
        factory.GetEncoder(Arg.Any<OutputFormat>()).Returns(encoder);
        var config = new ServerConfiguration
        {
            Paths = new PathSettings { Data = _data },
            Transcoding = new TranscodingSettings { AbandonedStreamSeconds = 3600 }
        };
        var service = new TranscoderService(factory, NullLogger<TranscoderService>.Instance, Options.Create(config), workers);
        _services.Add(service);
        return service;
    }

    [Theory]
    [InlineData(1, 8, 8)]   // an older or lower setting never holds transcodes back
    [InlineData(8, 8, 8)]
    [InlineData(12, 8, 12)] // a higher one still counts
    public void WorkerCount_IsAtLeastOnePerCpuThread(int configured, int processorCount, int expected) =>
        Assert.Equal(expected, TranscoderService.WorkerCount(configured, processorCount));

    private static TranscodingJobRequest FileRequest()
    {
        var track = new Track
        {
            Id = Guid.NewGuid(),
            Title = "test",
            AudioFile = new AudioFile { FilePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.wav") },
        };
        return new TranscodingJobRequest(track, "pcm", OutputFormat.FLAC, TranscodeOutput.File);
    }

    private static Task Release(TranscoderService service, Guid jobId, Guid owner) => service.Release(jobId, owner);

    /// <summary>A job that's running and holds the only worker until the test finishes it.</summary>
    private static async Task<TranscodingJob> StartBlocker(TranscoderService service, GateEncoder encoder)
    {
        var blocker = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        await encoder.Gate(blocker.Id).Started.Task.WaitAsync(Timeout);
        return blocker;
    }

    [Fact]
    public async Task StartJob_SameOutputAtOnce_SharesOneJob()
    {
        var encoder = new GateEncoder { ConfigureGate = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var service = CreateService(encoder);
        var request = FileRequest();

        var first = Task.Run(() => service.StartJob(request, TranscodePriority.Background, Guid.NewGuid()));
        await encoder.Configuring.Task.WaitAsync(Timeout);
        var second = Task.Run(() => service.StartJob(request with { }, TranscodePriority.Background, Guid.NewGuid()));
        encoder.ConfigureGate.SetResult();

        var jobs = await Task.WhenAll(first, second).WaitAsync(Timeout);

        Assert.Same(jobs[0], jobs[1]);
        Assert.Equal(1, encoder.Configures);
    }

    [Fact]
    public async Task BackgroundJobAskedForPlayback_RunsOnceAndFirst()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var blocker = await StartBlocker(service, encoder);
        var a = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        var request = FileRequest();
        var x = await service.StartJob(request, TranscodePriority.Background, Guid.NewGuid());
        Assert.Equal(2, service.QueuePosition(x.Id));

        var played = await service.StartJob(request, TranscodePriority.Playback);

        Assert.Same(x, played);
        Assert.Equal(TranscodePriority.Playback, x.Priority);
        Assert.Equal(1, service.QueuePosition(x.Id));
        Assert.Equal(2, service.QueuePosition(a.Id));

        encoder.Gate(blocker.Id).Finish.SetResult();
        await encoder.Gate(x.Id).Started.Task.WaitAsync(Timeout);
        Assert.Equal(TranscodeStatus.Queued, a.Status);
        encoder.Gate(x.Id).Finish.SetResult();
        await x.Completion.WaitAsync(Timeout);

        await encoder.Gate(a.Id).Started.Task.WaitAsync(Timeout);
        encoder.Gate(a.Id).Finish.SetResult();
        await a.Completion.WaitAsync(Timeout);

        // the worker has read past x's old place in the background lane once a job queued after it has run
        var sentinel = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        encoder.Gate(sentinel.Id).Finish.SetResult();
        await sentinel.Completion.WaitAsync(Timeout);

        Assert.Equal(1, encoder.Gate(x.Id).Starts);
        Assert.Equal(TranscodeStatus.Completed, x.Status);
    }

    [Fact]
    public async Task ReleaseRacesANewOwner_TheNewOwnerNeverGetsACancelledJob()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var blocker = await StartBlocker(service, encoder);

        for (var round = 0; round < 200; round++)
        {
            var request = FileRequest();
            var ownerA = Guid.NewGuid();
            var ownerB = Guid.NewGuid();
            var held = await service.StartJob(request, TranscodePriority.Background, ownerA);

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = Task.Run(async () =>
            {
                await gate.Task;
                await Release(service, held.Id, ownerA);
            });
            var join = Task.Run(async () =>
            {
                await gate.Task;
                return await service.StartJob(request with { }, TranscodePriority.Background, ownerB);
            });
            gate.SetResult();
            await release.WaitAsync(Timeout);
            var joined = await join.WaitAsync(Timeout);

            Assert.NotEqual(TranscodeStatus.Cancelled, joined.Status);
            Assert.Equal(TranscodeStatus.Queued, joined.Status);
            if (joined != held)
            {
                Assert.Equal(TranscodeStatus.Cancelled, held.Status);
            }

            await Release(service, joined.Id, ownerB);
            Assert.Equal(TranscodeStatus.Cancelled, joined.Status);
        }

        encoder.Gate(blocker.Id).Finish.SetResult();
        await blocker.Completion.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Release_LastOwnerOfAQueuedJob_CancelsItAndItNeverRuns()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var blocker = await StartBlocker(service, encoder);
        var owner = Guid.NewGuid();
        var job = await service.StartJob(FileRequest(), TranscodePriority.Background, owner);
        Assert.Equal(1, service.QueuePosition(job.Id));

        await Release(service, job.Id, owner);

        Assert.Equal(TranscodeStatus.Cancelled, job.Status);
        Assert.True(job.Completion.IsCanceled);
        Assert.Null(service.QueuePosition(job.Id));

        encoder.Gate(blocker.Id).Finish.SetResult();
        await blocker.Completion.WaitAsync(Timeout);
        var after = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        encoder.Gate(after.Id).Finish.SetResult();
        await after.Completion.WaitAsync(Timeout);

        Assert.Equal(0, encoder.Gate(job.Id).Starts);
    }

    [Fact]
    public async Task Release_LastOwnerOfARunningJob_StopsIt()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var owner = Guid.NewGuid();
        var job = await service.StartJob(FileRequest(), TranscodePriority.Background, owner);
        await encoder.Gate(job.Id).Started.Task.WaitAsync(Timeout);
        Assert.Equal(TranscodeStatus.Running, job.Status);

        await Release(service, job.Id, owner);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.Completion.WaitAsync(Timeout));
        Assert.Equal(TranscodeStatus.Cancelled, job.Status);
        Assert.False(File.Exists(Path.Combine(job.OutputDirectory, job.OutputFile)));
        Assert.False(File.Exists(job.ResultPath));
    }

    [Fact]
    public async Task Release_PinnedJob_KeepsRunning()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var owner = Guid.NewGuid();
        var request = FileRequest();
        var job = await service.StartJob(request, TranscodePriority.Background, owner);
        // a client fetching the file pins the job
        Assert.Same(job, await service.StartJob(request, TranscodePriority.Background));
        await encoder.Gate(job.Id).Started.Task.WaitAsync(Timeout);

        await Release(service, job.Id, owner);
        Assert.Equal(TranscodeStatus.Running, job.Status);
        encoder.Gate(job.Id).Finish.SetResult();
        await job.Completion.WaitAsync(Timeout);

        Assert.Equal(TranscodeStatus.Completed, job.Status);
        Assert.True(File.Exists(job.ResultPath));
    }

    [Fact]
    public async Task StartJob_EncoderThrows_TheCallerGetsItAndTheNextStartWorks()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var request = FileRequest();
        encoder.FailNextConfigure();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.StartJob(request, TranscodePriority.Background, Guid.NewGuid()).WaitAsync(Timeout));

        var job = await service.StartJob(request, TranscodePriority.Background, Guid.NewGuid()).WaitAsync(Timeout);
        encoder.Gate(job.Id).Finish.SetResult();
        await job.Completion.WaitAsync(Timeout);
        Assert.Equal(TranscodeStatus.Completed, job.Status);
    }

    [Fact]
    public async Task Dispose_StopsTheRunningJobAndRefusesNewOnes()
    {
        var encoder = new GateEncoder();
        var service = CreateService(encoder);
        var running = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        await encoder.Gate(running.Id).Started.Task.WaitAsync(Timeout);

        service.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.Completion.WaitAsync(Timeout));
        Assert.Equal(TranscodeStatus.Cancelled, running.Status);
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid()).WaitAsync(Timeout));
    }
}
