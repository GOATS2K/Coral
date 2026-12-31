using CliWrap;
using CliWrap.Buffered;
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
/// Runs FFmpeg (and, for the queue tests, sh) for real. Writes to ApplicationConfiguration's HLS and transcode
/// directories, so it only runs when the user points CORAL_Paths__Data at a scratch directory (the test run sets its own
/// otherwise; see TestEnvironment).
/// </summary>
public class TranscoderServiceTests : IDisposable
{
    private readonly string _workDirectory = Path.Combine(Path.GetTempPath(), $"coral-transcoder-tests-{Guid.NewGuid()}");
    private readonly string _flacSource = Path.Combine(AppContext.BaseDirectory, "Content",
        "Mars - Who Discovered Me - 2023 - FLAC", "01 - Mars - Gallileo (feat. Copernicus) (NASA Remix).flac");
    /// <summary>Each test's own: a new service deletes the conversions it finds in its folder.</summary>
    private readonly string _data = Path.Combine(ApplicationConfiguration.AppData, $"transcoder-{Guid.NewGuid():N}");
    private readonly List<TranscoderService> _services = new();

    public TranscoderServiceTests()
    {
        Directory.CreateDirectory(_workDirectory);
    }

    public void Dispose()
    {
        foreach (var service in _services)
        {
            service.Dispose();
        }
        Directory.Delete(_workDirectory, recursive: true);
    }

    private static void SkipUnlessScratchData()
    {
        Skip.IfNot(Coral.TestProviders.TestEnvironment.UserSetDataFolder,
            "Set CORAL_Paths__Data to a scratch directory to run transcoder tests.");
        Ffmpeg.SkipUnlessInstalled();
        Directory.CreateDirectory(ApplicationConfiguration.HLSDirectory);
    }

    /// <summary>For the tests with a <see cref="SleepEncoder"/>, which runs a shell script.</summary>
    private static void SkipUnlessScratchDataAndShell()
    {
        SkipUnlessScratchData();
        Skip.IfNot(CommonEncoderMethods.CheckEncoderExists("sh"), "sh must be on PATH to run this test. Windows has none of its own.");
    }

    private TranscoderService CreateService(IEncoderFactory? factory = null, int workers = 2, int abandonedStreamSeconds = 60)
    {
        var config = new ServerConfiguration
        {
            Paths = new PathSettings { Data = _data },
            Transcoding = new TranscodingSettings
            {
                AbandonedStreamSeconds = abandonedStreamSeconds,
            }
        };
        var service = new TranscoderService(factory ?? new EncoderFactory(), NullLogger<TranscoderService>.Instance, Options.Create(config), workers);
        _services.Add(service);
        return service;
    }

    private static Track TrackFor(string path) => new()
    {
        Id = Guid.NewGuid(),
        Title = Path.GetFileNameWithoutExtension(path),
        AudioFile = new AudioFile { FilePath = path },
    };

    /// <summary>Makes a test source in another format from the FLAC fixture.</summary>
    private async Task<string> MakeSource(string fileName, params string[] codecArgs)
    {
        var path = Path.Combine(_workDirectory, fileName);
        await Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", _flacSource, "-map", "0:a:0", .. codecArgs, "-y", path])
            .ExecuteAsync();
        return path;
    }

    private static async Task<string> AudioCodec(string path)
    {
        var result = await Cli.Wrap("ffprobe")
            .WithArguments(["-v", "error", "-select_streams", "a:0", "-show_entries", "stream=codec_name", "-of", "csv=p=0", path])
            .ExecuteBufferedAsync();
        // MPEG-TS lists the stream once per program as well
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
    }

    /// <summary>The MD5 of the decoded samples, so two files can be compared sample for sample.</summary>
    private static async Task<string> SampleHash(string path)
    {
        var result = await Cli.Wrap("ffmpeg")
            .WithArguments(["-hide_banner", "-loglevel", "error", "-i", path, "-map", "0:a:0", "-f", "md5", "-"])
            .ExecuteBufferedAsync();
        return result.StandardOutput.Trim();
    }

    /// <summary>An encoder that writes its output after a delay, so tests control how long a job runs.</summary>
    private class SleepEncoder(double seconds, bool writeFirst = false) : IEncoder
    {
        public string ExecutableName => "sh";
        public string FileExtension(TranscodingJobRequest request) => "bin";
        public bool EnsureEncoderExists() => true;

        public void ConfigureCommands(TranscodingJob job)
        {
            var script = writeFirst
                ? $"echo x > '{job.OutputFile}'; sleep {seconds}"
                : $"sleep {seconds}; echo x > '{job.OutputFile}'";
            job.TranscodingCommand = Cli.Wrap("sh")
                .WithWorkingDirectory(job.OutputDirectory)
                .WithArguments(["-c", script]);
        }
    }

    private static IEncoderFactory FactoryFor(IEncoder encoder)
    {
        var factory = Substitute.For<IEncoderFactory>();
        factory.GetEncoder(Arg.Any<OutputFormat>()).Returns(encoder);
        return factory;
    }

    private TranscodingJobRequest FileRequest() =>
        new(TrackFor(Path.Combine(_workDirectory, $"{Guid.NewGuid()}.wav")), "pcm", OutputFormat.FLAC, TranscodeOutput.File);

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 10_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(20);
        }
    }

    // ---- encoding with FFmpeg ----

    [SkippableFact]
    public async Task AConvertedStream_BeginsAtItsStart_AndTheWholeOneIsBetter()
    {
        SkipUnlessScratchData();
        var service = CreateService();
        var track = TrackFor(await MakeSource("ten.flac", "-af", "apad=whole_dur=10", "-t", "10"));
        var whole = new TranscodingJobRequest(track, "flac", OutputFormat.AAC, TranscodeOutput.Hls, Bitrate: 128);

        var part = await service.StartJob(whole with { Start = 7 }, TranscodePriority.Playback);
        await part.Completion;
        Assert.Equal(7, part.Request.Start);
        Assert.InRange(await PlaylistSeconds(part), 2.9, 3.2);

        var all = await service.StartJob(whole, TranscodePriority.Playback);
        await all.Completion;
        Assert.NotEqual(part.Id, all.Id);
        Assert.InRange(await PlaylistSeconds(all), 9.9, 10.2);
        Assert.Equal(all.Id, (await service.StartJob(whole with { Start = 5 }, TranscodePriority.Playback)).Id);
    }

    private static async Task<double> PlaylistSeconds(TranscodingJob job) => (await File.ReadAllLinesAsync(job.ResultPath))
        .Where(l => l.StartsWith("#EXTINF:")).Sum(l => double.Parse(l[8..].TrimEnd(','), System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public async Task StartJob_NoEncoderForFormat_Throws()
    {
        var factory = Substitute.For<IEncoderFactory>();
        factory.GetEncoder(OutputFormat.MP3).Returns((IEncoder?)null);
        var service = CreateService(factory);

        var ex = await Assert.ThrowsAsync<EncoderUnavailableException>(() => service.StartJob(
            new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.MP3, TranscodeOutput.File, Bitrate: 320),
            TranscodePriority.Playback));
        Assert.Equal(OutputFormat.MP3, ex.Format);
    }

    [Fact]
    public async Task StartJob_EncoderNotInstalled_SaysWhichProgramIsMissing()
    {
        var encoder = Substitute.For<IEncoder>();
        encoder.ExecutableName.Returns("qaac");
        encoder.EnsureEncoderExists().Returns(false);
        var factory = Substitute.For<IEncoderFactory>();
        factory.GetEncoder(OutputFormat.AAC).Returns(encoder);
        factory.GetPrograms(OutputFormat.AAC).Returns(["qaac", "ffmpeg"]);
        var service = CreateService(factory);

        var ex = await Assert.ThrowsAsync<EncoderUnavailableException>(() => service.StartJob(
            new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.AAC, TranscodeOutput.File, Bitrate: 256),
            TranscodePriority.Playback));
        Assert.Equal("This server can’t encode AAC. Install qaac or ffmpeg on the server.", ex.Message);
    }

    [SkippableFact]
    public async Task StartJob_WavToFlacFile_KeepsTheSamples()
    {
        SkipUnlessScratchData();
        var wav = await MakeSource("source.wav", "-c:a", "pcm_s24le");
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(TrackFor(wav), "pcm", OutputFormat.FLAC, TranscodeOutput.File), TranscodePriority.Playback);
        await job.Completion;

        Assert.Equal(TranscodeStatus.Completed, job.Status);
        Assert.Same(job, service.GetJob(job.Id));
        Assert.Equal("flac", await AudioCodec(job.ResultPath));
        Assert.Equal(await SampleHash(wav), await SampleHash(job.ResultPath));
    }

    [SkippableTheory]
    [InlineData(OutputFormat.FLAC, "flac", null, "88200")]
    [InlineData(OutputFormat.AAC, "aac", 192, "44100")]
    public async Task StartJob_Dsd_IsConvertedAtARateAppsCanPlay(OutputFormat format, string codec, int? bitrate, string sampleRate)
    {
        SkipUnlessScratchData();
        var dsf = Path.Combine(_workDirectory, "source.dsf");
        DsfFile.Write(dsf, seconds: 2);
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(TrackFor(dsf), "dsd", format, TranscodeOutput.File, Bitrate: bitrate), TranscodePriority.Playback);
        await job.Completion;

        Assert.Equal(TranscodeStatus.Completed, job.Status);
        Assert.Equal(codec, await AudioCodec(job.ResultPath));
        var probe = await Cli.Wrap("ffprobe")
            .WithArguments(["-v", "error", "-show_entries", "stream=sample_rate", "-of", "csv=p=0", job.ResultPath])
            .ExecuteBufferedAsync();
        Assert.Equal(sampleRate, probe.StandardOutput.Trim());
    }

    [SkippableFact]
    public async Task StartJob_FlacToAlacFile_KeepsTheSamples()
    {
        SkipUnlessScratchData();
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.ALAC, TranscodeOutput.File), TranscodePriority.Playback);
        await job.Completion;

        Assert.Equal("alac", await AudioCodec(job.ResultPath));
        Assert.EndsWith(".m4a", job.ResultPath);
        Assert.Equal(await SampleHash(_flacSource), await SampleHash(job.ResultPath));
    }

    [SkippableFact]
    public async Task StartJob_FlacToAacFile_KeepsTheTags()
    {
        SkipUnlessScratchData();
        var source = await MakeSource("tagged.flac", "-metadata", "title=The Wolves", "-metadata", "artist=Amy Steele",
            "-metadata", "album=Remixes", "-metadata", "track=3");
        var track = TrackFor(source);
        (track.Title, track.ArtistTag, track.TrackNumber, track.Album) = ("The Wolves", "Amy Steele", 3, new Album { Name = "Remixes" });
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(track, "flac", OutputFormat.AAC, TranscodeOutput.File, Bitrate: 192), TranscodePriority.Playback);
        await job.Completion;

        var probe = await Cli.Wrap("ffprobe")
            .WithArguments(["-v", "error", "-show_entries", "format_tags=title,artist,album,track", "-of", "default=nw=1:nk=1", job.ResultPath])
            .ExecuteBufferedAsync();
        Assert.Equal(["3", "Amy Steele", "Remixes", "The Wolves"],
            probe.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal));
    }

    [SkippableFact]
    public async Task StartJob_FlacToAacFile_EncodesAac()
    {
        SkipUnlessScratchData();
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.AAC, TranscodeOutput.File, Bitrate: 192), TranscodePriority.Playback);
        await job.Completion;

        Assert.Equal("aac", await AudioCodec(job.ResultPath));
    }

    [SkippableFact]
    public async Task StartJob_SameRequestTwice_ReturnsTheSameJob()
    {
        SkipUnlessScratchData();
        var service = CreateService();
        var request = new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.AAC, TranscodeOutput.File, Bitrate: 128);

        var first = await service.StartJob(request, TranscodePriority.Background);
        var second = await service.StartJob(request with { }, TranscodePriority.Background);
        var otherBitrate = await service.StartJob(request with { Bitrate = 256 }, TranscodePriority.Background);
        await Task.WhenAll(first.Completion, otherBitrate.Completion);

        Assert.Same(first, second);
        Assert.NotEqual(first.Id, otherBitrate.Id);
        Assert.NotEqual(first.ResultPath, otherBitrate.ResultPath);
    }

    [SkippableFact]
    public async Task StartJob_AReplacedFile_GetsANewStream()
    {
        SkipUnlessScratchData();
        var service = CreateService();
        var source = await MakeSource("song.flac");
        var request = new TranscodingJobRequest(TrackFor(source), "flac", OutputFormat.Remux, TranscodeOutput.Hls);
        var before = await service.StartJob(request, TranscodePriority.Playback);
        await before.Completion;

        await MakeSource("song.flac", "-t", "0.5");
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(1));
        var after = await service.StartJob(request, TranscodePriority.Playback);
        await after.Completion;

        Assert.NotEqual(before.Id, after.Id);
        Assert.True(Seconds(after) < Seconds(before));

        static double Seconds(TranscodingJob job) => File.ReadAllLines(job.ResultPath).Where(l => l.StartsWith("#EXTINF:"))
            .Sum(l => double.Parse(l["#EXTINF:".Length..].Split(',')[0], System.Globalization.CultureInfo.InvariantCulture));
    }

    [SkippableFact]
    public async Task StartJob_FinishedFileFromAnEarlierRun_IsReusedWithoutTranscoding()
    {
        SkipUnlessScratchData();
        var request = new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.FLAC, TranscodeOutput.File);
        var first = await CreateService().StartJob(request, TranscodePriority.Background);
        await first.Completion;
        var written = File.GetLastWriteTimeUtc(first.ResultPath);

        // a new service instance, as after a server restart
        var second = await CreateService().StartJob(request, TranscodePriority.Background);

        Assert.Equal(TranscodeStatus.Completed, second.Status);
        Assert.True(second.Completion.IsCompletedSuccessfully);
        Assert.Equal(first.ResultPath, second.ResultPath);
        Assert.Equal(written, File.GetLastWriteTimeUtc(second.ResultPath));
    }

    [SkippableFact]
    public async Task StartJob_Mp3RemuxToHlsTs_WritesMp3Segments()
    {
        SkipUnlessScratchData();
        var mp3 = await MakeSource("source.mp3", "-c:a", "libmp3lame", "-b:a", "192k");
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(
            TrackFor(mp3), "mp3", OutputFormat.Remux, TranscodeOutput.Hls, HlsSegmentType.Ts), TranscodePriority.Playback);
        await job.Completion;

        Assert.Equal(TranscodeStatus.Completed, job.Status);
        Assert.Equal(Path.Combine(ApplicationConfiguration.HLSDirectory, job.Id.ToString()), job.OutputDirectory);
        var segment = Directory.GetFiles(job.OutputDirectory, "*.ts").OrderBy(f => f).First();
        Assert.Equal("mp3", await AudioCodec(segment));
        Assert.Contains("#EXT-X-ENDLIST", await File.ReadAllTextAsync(job.ResultPath));
    }

    [SkippableFact]
    public async Task StartJob_FlacToAacHlsFmp4_WritesAacSegments()
    {
        SkipUnlessScratchData();
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(
            TrackFor(_flacSource), "flac", OutputFormat.AAC, TranscodeOutput.Hls, HlsSegmentType.Fmp4, Bitrate: 256), TranscodePriority.Playback);
        await job.Completion;

        Assert.Equal(TranscodeStatus.Completed, job.Status);
        Assert.Equal("aac", await AudioCodec(Path.Combine(job.OutputDirectory, "init.mp4")));
    }

    [SkippableFact]
    public async Task StartJob_UnreadableSource_FailsWithError()
    {
        SkipUnlessScratchData();
        var broken = Path.Combine(_workDirectory, "broken.flac");
        await File.WriteAllTextAsync(broken, "not audio");
        var service = CreateService();

        var job = await service.StartJob(new TranscodingJobRequest(TrackFor(broken), "flac", OutputFormat.FLAC, TranscodeOutput.File), TranscodePriority.Playback);

        await Assert.ThrowsAsync<ApplicationException>(() => job.Completion);
        Assert.Equal(TranscodeStatus.Failed, job.Status);
        Assert.NotNull(job.Error);
        Assert.False(File.Exists(job.ResultPath));
    }

    // ---- the queue ----

    [SkippableFact]
    public async Task Queue_RunsPlaybackBeforeBackground_FirstInFirstOutWithinEach()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(0.3)), workers: 1);
        var finished = new List<string>();

        var blocker = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        await WaitUntil(() => blocker.Status == TranscodeStatus.Running);
        var background1 = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        var background2 = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        var playback1 = await service.StartJob(FileRequest(), TranscodePriority.Playback);
        var playback2 = await service.StartJob(FileRequest(), TranscodePriority.Playback);

        Assert.Equal(1, service.QueuePosition(playback1.Id));
        Assert.Equal(2, service.QueuePosition(playback2.Id));
        Assert.Equal(3, service.QueuePosition(background1.Id));
        Assert.Equal(4, service.QueuePosition(background2.Id));
        Assert.Null(service.QueuePosition(blocker.Id));

        var named = new[] { ("playback1", playback1), ("playback2", playback2), ("background1", background1), ("background2", background2) };
        await Task.WhenAll(named.Select(async n =>
        {
            await n.Item2.Completion;
            lock (finished) finished.Add(n.Item1);
        }));

        Assert.Equal(["playback1", "playback2", "background1", "background2"], finished);
    }

    [SkippableFact]
    public async Task Queue_NeverRunsMoreJobsThanWorkers()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(0.3)), workers: 2);

        var jobs = new List<TranscodingJob>();
        for (var i = 0; i < 6; i++)
        {
            jobs.Add(await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid()));
        }

        var mostRunning = 0;
        while (!jobs.All(j => j.Completion.IsCompleted))
        {
            mostRunning = Math.Max(mostRunning, jobs.Count(j => j.Status == TranscodeStatus.Running));
            await Task.Delay(10);
        }

        Assert.Equal(2, mostRunning);
        Assert.All(jobs, j => Assert.Equal(TranscodeStatus.Completed, j.Status));
    }

    [SkippableFact]
    public async Task Queue_BackgroundJobRequestedForPlayback_MovesToThePlaybackLane()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(0.3)), workers: 1);
        var blocker = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        await WaitUntil(() => blocker.Status == TranscodeStatus.Running);
        var other = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        var request = FileRequest();
        var synced = await service.StartJob(request, TranscodePriority.Background, Guid.NewGuid());
        Assert.Equal(2, service.QueuePosition(synced.Id));

        var played = await service.StartJob(request, TranscodePriority.Playback);

        Assert.Same(synced, played);
        Assert.Equal(TranscodePriority.Playback, played.Priority);
        Assert.Equal(1, service.QueuePosition(played.Id));
        Assert.Equal(2, service.QueuePosition(other.Id));
    }

    [SkippableFact]
    public async Task Release_LastOwnerOfAQueuedJob_CancelsItAndLeavesSharedJobsAlone()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(0.3)), workers: 1);
        var blocker = await service.StartJob(FileRequest(), TranscodePriority.Background, Guid.NewGuid());
        await WaitUntil(() => blocker.Status == TranscodeStatus.Running);
        var syncA = Guid.NewGuid();
        var syncB = Guid.NewGuid();
        var onlyA = await service.StartJob(FileRequest(), TranscodePriority.Background, syncA);
        var sharedRequest = FileRequest();
        var shared = await service.StartJob(sharedRequest, TranscodePriority.Background, syncA);
        await service.StartJob(sharedRequest, TranscodePriority.Background, syncB);

        await service.Release(onlyA.Id, syncA);
        await service.Release(shared.Id, syncA);

        Assert.Equal(TranscodeStatus.Cancelled, onlyA.Status);
        Assert.True(onlyA.Completion.IsCanceled);
        Assert.Null(service.QueuePosition(onlyA.Id));
        Assert.Equal(TranscodeStatus.Queued, shared.Status);
        await shared.Completion;
        Assert.Equal(TranscodeStatus.Completed, shared.Status);
    }

    [SkippableFact]
    public async Task Release_LastOwnerOfARunningJob_StopsTheEncoder()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(30)), workers: 1);
        var owner = Guid.NewGuid();
        var job = await service.StartJob(FileRequest(), TranscodePriority.Background, owner);
        await WaitUntil(() => job.Status == TranscodeStatus.Running);

        await service.Release(job.Id, owner);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.Completion);
        Assert.Equal(TranscodeStatus.Cancelled, job.Status);
        Assert.False(File.Exists(Path.Combine(job.OutputDirectory, job.OutputFile)));
    }

    [SkippableFact]
    public async Task Release_PinnedJob_KeepsRunning()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(0.2)), workers: 1);
        var owner = Guid.NewGuid();
        var request = FileRequest();
        var job = await service.StartJob(request, TranscodePriority.Background, owner);
        // a client fetching the file pins the job
        await service.StartJob(request, TranscodePriority.Background);

        await service.Release(job.Id, owner);
        await job.Completion;

        Assert.Equal(TranscodeStatus.Completed, job.Status);
    }

    [SkippableFact]
    public async Task AbandonedStream_IsStoppedAndItsFilesRemoved()
    {
        SkipUnlessScratchDataAndShell();
        // writes the playlist at once, then keeps "encoding"
        var service = CreateService(FactoryFor(new SleepEncoder(30, writeFirst: true)), workers: 1, abandonedStreamSeconds: 1);
        var job = await service.StartJob(
            new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.FLAC, TranscodeOutput.Hls), TranscodePriority.Playback);
        Assert.True(Directory.Exists(job.OutputDirectory));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.Completion.WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal(TranscodeStatus.Cancelled, job.Status);
        await WaitUntil(() => !Directory.Exists(job.OutputDirectory));
    }

    [SkippableFact]
    public async Task ListenedStream_KeepsEncoding()
    {
        SkipUnlessScratchDataAndShell();
        var service = CreateService(FactoryFor(new SleepEncoder(2.5, writeFirst: true)), workers: 1, abandonedStreamSeconds: 1);
        var job = await service.StartJob(
            new TranscodingJobRequest(TrackFor(_flacSource), "flac", OutputFormat.FLAC, TranscodeOutput.Hls), TranscodePriority.Playback);

        while (!job.Completion.IsCompleted)
        {
            service.MarkAccessed(job.Id); // the player fetching segments
            await Task.Delay(200);
        }

        Assert.Equal(TranscodeStatus.Completed, job.Status);
    }
}
