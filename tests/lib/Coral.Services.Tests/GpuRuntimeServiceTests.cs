using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Coral.Database;
using Coral.Database.Models;
using Coral.Inference.GpuRuntime;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// The GPU files with fakes: a fake NVIDIA driver, archives served by a fake HTTP handler, a scratch data folder and
/// an in-memory database for the held scans.
/// </summary>
public sealed class GpuRuntimeServiceTests : IAsyncLifetime
{
    private const string Platform = "linux-x64";
    private readonly string _data = Path.Combine(Path.GetTempPath(), "coral-gpu-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private ServiceProvider _services = null!;
    private readonly FakeHandler _http = new();
    private readonly FakeOffer _offer = new();
    private readonly QueueWatch _queued = new();

    /// <summary>Reads the folder's hold at the moment each scan is queued, as a client reading the folders then would.</summary>
    private sealed class QueueWatch : IScanQueueListener
    {
        public Func<MusicLibrary, Task<bool>>? IsHeld;
        public readonly List<(ScanJob Job, bool Held)> Seen = [];

        public async Task Queued(ScanJob job) => Seen.Add((job, await IsHeld!(job.Library)));
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_data);
        await _connection.OpenAsync();
        _services = new ServiceCollection()
            .AddDbContext<CoralDbContext>(o => o.UseSqlite(_connection))
            .AddSingleton<IScanChannel, ScanChannel>()
            .AddSingleton<IScanQueueListener>(_queued)
            .BuildServiceProvider();
        _queued.IsHeld = IsHeld;
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CoralDbContext>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_data)) Directory.Delete(_data, recursive: true);
    }

    [Fact]
    public async Task Download_InstallsTheFiles_AndKeepsTheHeldScansForTheRestart()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))), ("b", Zip(("lib/b.so", "BBBBBB"))));
        await using var run = await Started(pins);
        var library = await AddLibrary(held: true);

        Assert.Equal(GpuStartResult.Started, await run.Service.StartDownload());
        var status = await WaitFor(run.Service, s => s.State != GpuState.Downloading);

        Assert.Equal(GpuState.RestartNeeded, status.State);
        var install = new GpuRuntimeFolder(_data).InstallDirectory(pins);
        Assert.Equal("AAAA", await File.ReadAllTextAsync(Path.Combine(install, "a.so")));
        Assert.Equal("BBBBBB", await File.ReadAllTextAsync(Path.Combine(install, "b.so")));
        Assert.Equal(InstallState.Installed, new GpuRuntimeFolder(_data).Check(pins, Platform).State);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_data, "gpu-runtime"), ".staging-*"));
        Assert.True(await IsHeld(library));
        Assert.Equal(1, await run.Service.HeldScanCount());
    }

    [Fact]
    public async Task WrongChecksum_FailsAndLeavesNothing_AndTheHeldScansRunOnTheCpu()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        _http.Replace(pins.For(Platform)!.Archives[0].Url, Zip(("lib/a.so", "EVIL")));
        await using var run = await Started(pins);
        var library = await AddLibrary(held: true);

        await run.Service.StartDownload();
        var status = await WaitFor(run.Service, s => s.State != GpuState.Downloading);

        Assert.Equal(GpuState.Failed, status.State);
        Assert.Equal(GpuFailure.Checksum, status.Reason);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_data, "gpu-runtime")));
        Assert.False(await IsHeld(library));
        Assert.Equal(library.Id, (await NextScan()).Library.Id);
    }

    [Fact]
    public async Task HttpError_FailsAsADownloadFailure()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        _http.Fail(pins.For(Platform)!.Archives[0].Url);
        await using var run = Start(pins);

        await run.Service.StartDownload();
        var status = await WaitFor(run.Service, s => s.State != GpuState.Downloading);

        Assert.Equal(GpuState.Failed, status.State);
        Assert.Equal(GpuFailure.Download, status.Reason);
    }

    [Fact]
    public async Task Cancel_MidStream_LeavesNothing_AndTheHeldScansRun()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        _http.Stall(pins.For(Platform)!.Archives[0].Url);
        await using var run = await Started(pins);
        var library = await AddLibrary(held: true);

        await run.Service.StartDownload();
        await _http.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(GpuState.Downloading, run.Service.Status().State);
        await run.Service.CancelDownload();
        var status = await WaitFor(run.Service, s => s.State != GpuState.Downloading);

        Assert.Equal(GpuState.Available, status.State);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_data, "gpu-runtime")));
        Assert.False(await IsHeld(library));
        Assert.Equal(library.Id, (await NextScan()).Library.Id);
    }

    [Fact]
    public async Task CancelThenDecline_AsTheWebOfferDoes_QueuesOneScan()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        _http.Stall(pins.For(Platform)!.Archives[0].Url);
        await using var run = await Started(pins);
        var library = await AddLibrary(held: true);

        await run.Service.StartDownload();
        await _http.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        // The dialog's Cancel: both requests at once, as close together as the web sends them.
        await Task.WhenAll(run.Service.CancelDownload(), run.Service.Decline());
        await WaitFor(run.Service, s => s.State != GpuState.Downloading);

        Assert.Equal(library.Id, (await NextScan()).Library.Id);
        await Task.Delay(300);
        Assert.False(_services.GetRequiredService<IScanChannel>().GetReader().TryRead(out var second), $"A second scan: {second}");
        Assert.False(await IsHeld(library));
        Assert.True(_offer.Declined);
    }

    [Fact]
    public async Task Download_DeletesTheFilesOfAnOlderOnnxRuntime_BeforeTheSpaceCheck()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        var folder = new GpuRuntimeFolder(_data);
        var old = folder.InstallDirectory(pins with { OnnxRuntime = "1.31.0" });
        Directory.CreateDirectory(old);
        await File.WriteAllTextAsync(Path.Combine(old, "a.so"), "OLD");
        GpuRuntimeFolder.WriteStamp(old, pins with { OnnxRuntime = "1.31.0" }, Platform);
        Assert.Equal(new InstallCheck(InstallState.OtherVersion, "1.31.0"), folder.Check(pins, Platform));

        var spaceCheckedWithOld = (bool?)null;
        var service = new GpuRuntimeService(new HttpClient(_http), pins, Platform, folder,
            new FakeDriver([new NvidiaDevice("NVIDIA GeForce RTX 3080", 13000, 86)]), _offer,
            _services.GetRequiredService<IServiceScopeFactory>(), NullLogger<GpuRuntimeService>.Instance,
            _ => { spaceCheckedWithOld = Directory.Exists(old); return long.MaxValue; },
            () => new LoaderSnapshot(false, OnnxRuntimeBuild.Cpu, false));
        using var stop = new CancellationTokenSource();
        var loop = service.RunAsync(stop.Token);
        Assert.Equal(GpuState.Available, service.Status().State);

        await service.StartDownload();
        Assert.Equal(GpuState.RestartNeeded, (await WaitFor(service, s => s.State != GpuState.Downloading)).State);

        Assert.False(spaceCheckedWithOld);
        Assert.False(Directory.Exists(old));
        Assert.Equal(["1.32.0"], Directory.GetDirectories(folder.Root).Select(Path.GetFileName));
        await stop.CancelAsync();
        await loop;
    }

    [Theory]
    [InlineData(null, GpuState.InUse)]
    [InlineData(true, GpuState.InUse)]
    [InlineData(false, GpuState.NotUsed)]
    public async Task BuiltInGpu_IsInUseWithNoFiles_AndNothingDownloads(bool? analysisOnGpu, GpuState expected)
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        var service = new GpuRuntimeService(new HttpClient(_http), pins, null, new GpuRuntimeFolder(_data),
            new FakeDriver([]), _offer, _services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<GpuRuntimeService>.Instance, loader: () => new LoaderSnapshot(false, OnnxRuntimeBuild.Cpu, analysisOnGpu),
            builtInGpu: "Apple M1 Pro");
        using var stop = new CancellationTokenSource();
        var loop = service.RunAsync(stop.Token);

        var status = service.Status();
        Assert.Equal(expected, status.State);
        Assert.True(status.BuiltIn);
        Assert.Equal("Apple M1 Pro", status.Gpu);
        Assert.Empty(status.Files);
        Assert.Equal(0, status.DownloadBytes);
        Assert.Equal(GpuStartResult.NotUsable, await service.StartDownload());
        Assert.False(Directory.Exists(new GpuRuntimeFolder(_data).Root) && Directory.EnumerateFileSystemEntries(new GpuRuntimeFolder(_data).Root).Any());
        await stop.CancelAsync();
        await loop;
    }

    [Fact]
    public async Task Remove_AndASecondStart_AreRefusedWhileADownloadRuns()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        _http.Stall(pins.For(Platform)!.Archives[0].Url);
        await using var run = await Started(pins);
        var library = await AddLibrary(held: true);

        Assert.Equal(GpuStartResult.Started, await run.Service.StartDownload());
        await _http.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(GpuRemoveResult.Downloading, await run.Service.Remove());
        Assert.Equal(GpuState.Downloading, run.Service.Status().State);
        Assert.True(await IsHeld(library));
        Assert.Equal(GpuStartResult.Busy, await run.Service.StartDownload());
        Assert.False(_services.GetRequiredService<IScanChannel>().GetReader().TryRead(out _));

        // The one download still cancels, and then Remove is answered again.
        await run.Service.CancelDownload();
        Assert.Equal(GpuState.Available, (await WaitFor(run.Service, s => s.State != GpuState.Downloading)).State);
        Assert.Equal(GpuRemoveResult.Removed, await run.Service.Remove());
    }

    [Fact]
    public async Task FreeSpace_IsCheckedAgainstSpaceBytes()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))), ("b", Zip(("lib/b.so", "BBBBBBBB"))));
        var platform = pins.For(Platform)!;
        // The rule: the files kept plus the largest archive. The dialog shows DownloadBytes, a different number.
        Assert.Equal(platform.InstalledBytes + platform.Archives.Max(a => a.Size), platform.SpaceBytes);
        Assert.NotEqual(platform.DownloadBytes, platform.SpaceBytes);

        await using (var tooSmall = Start(pins, freeSpace: platform.SpaceBytes - 1))
        {
            await tooSmall.Service.StartDownload();
            var status = await WaitFor(tooSmall.Service, s => s.State != GpuState.Downloading);
            Assert.Equal(GpuState.Failed, status.State);
            Assert.Equal(GpuFailure.Space, status.Reason);
        }

        await using var enough = Start(pins, freeSpace: platform.SpaceBytes);
        await enough.Service.StartDownload();
        Assert.Equal(GpuState.RestartNeeded, (await WaitFor(enough.Service, s => s.State != GpuState.Downloading)).State);
    }

    [Fact]
    public async Task Restart_AfterAnInterruptedDownload_CleansTheStagingFolder_AndRunsTheHeldScansOnTheCpu()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        var library = await AddLibrary(held: true);
        // What a download stopped by the server going down leaves: a staging folder with part of an archive.
        var folder = new GpuRuntimeFolder(_data);
        var staging = folder.NewStaging();
        await File.WriteAllTextAsync(Path.Combine(staging, ".download"), "AA");

        // The start: the loader cleans the folder, then the service's loop starts.
        folder.CleanUp();
        await using var run = Start(pins);
        var scan = await NextScan();

        Assert.False(Directory.Exists(staging));
        Assert.Equal(library.Id, scan.Library.Id);
        Assert.Equal(ScanTrigger.LibraryAdded, scan.Trigger);
        Assert.False(await IsHeld(library));
        Assert.Equal(GpuState.Available, run.Service.Status().State);
    }

    [Fact]
    public async Task Restart_AfterAFinishedDownload_RunsTheHeldScansOnTheGpu()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        MusicLibrary library;
        await using (var first = await Started(pins))
        {
            library = await AddLibrary(held: true);
            await first.Service.StartDownload();
            Assert.Equal(GpuState.RestartNeeded, (await WaitFor(first.Service, s => s.State != GpuState.Downloading)).State);
            Assert.True(await IsHeld(library));
        }

        new GpuRuntimeFolder(_data).CleanUp();
        var loader = OnnxRuntimeLoader.Choose(new GpuRuntimeFolder(_data).Check(pins, Platform), pins, "");
        Assert.True(loader.Gpu);
        await using var restarted = Start(pins, loader: new LoaderSnapshot(true, OnnxRuntimeBuild.Gpu, true));

        Assert.Equal(library.Id, (await NextScan()).Library.Id);
        Assert.False(await IsHeld(library));
        Assert.Equal(GpuState.InUse, restarted.Service.Status().State);
    }

    [Fact]
    public async Task Status_FollowsTheDriverAndWhatLoaded()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        await using (var none = Start(pins, devices: []))
            Assert.Equal(GpuState.None, none.Service.Status().State);
        await using (var old = Start(pins, devices: [new NvidiaDevice("GTX 1080", 13000, 61)]))
            Assert.Equal(GpuState.None, old.Service.Status().State);
        await using (var driver = Start(pins, devices: [new NvidiaDevice("RTX 3080", 12080, 86)]))
        {
            var status = driver.Service.Status();
            Assert.Equal(GpuState.DriverTooOld, status.State);
            Assert.Equal("RTX 3080", status.Gpu);
            Assert.Equal("580", status.MinDriver);
        }

        await using (var first = Start(pins))
        {
            var status = first.Service.Status();
            Assert.Equal(GpuState.Available, status.State);
            Assert.Equal(pins.For(Platform)!.DownloadBytes, status.DownloadBytes);
            await first.Service.StartDownload();
            await WaitFor(first.Service, s => s.State != GpuState.Downloading);
        }

        await using (var notUsed = Start(pins, loader: new LoaderSnapshot(true, OnnxRuntimeBuild.Gpu, false)))
            Assert.Equal(GpuState.NotUsed, notUsed.Service.Status().State);
        await using (var loadFailed = Start(pins, loader: new LoaderSnapshot(true, OnnxRuntimeBuild.Cpu, null)))
            Assert.Equal(GpuState.NotUsed, loadFailed.Service.Status().State);
    }

    [Fact]
    public async Task Remove_WaitsForTheRestartWhenTheGpuBuildIsLoaded()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        await using (var first = Start(pins))
        {
            await first.Service.StartDownload();
            await WaitFor(first.Service, s => s.State != GpuState.Downloading);
        }

        await using (var loaded = Start(pins, loader: new LoaderSnapshot(true, OnnxRuntimeBuild.Gpu, true)))
        {
            Assert.Equal(GpuRemoveResult.AtRestart, await loaded.Service.Remove());
            Assert.Equal(GpuState.RemoveRestart, loaded.Service.Status().State);
        }

        var folder = new GpuRuntimeFolder(_data);
        Assert.True(folder.RemovePending);
        folder.CleanUp();
        Assert.Equal(InstallState.NotInstalled, folder.Check(pins, Platform).State);
        Assert.False(folder.RemovePending);
    }

    [Fact]
    public async Task Remove_WhileWaitingForTheRestart_RunsTheHeldScans()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        await using var run = await Started(pins);
        var library = await AddLibrary(held: true);
        await run.Service.StartDownload();
        Assert.Equal(GpuState.RestartNeeded, (await WaitFor(run.Service, s => s.State != GpuState.Downloading)).State);
        Assert.True(await IsHeld(library));

        Assert.Equal(GpuRemoveResult.Removed, await run.Service.Remove());

        Assert.Equal(GpuState.Available, run.Service.Status().State);
        Assert.False(await IsHeld(library));
        Assert.Equal(library.Id, (await NextScan()).Library.Id);
    }

    [Fact]
    public async Task Remove_DeletesAtOnceWhenTheCpuBuildIsLoaded()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        await using var run = Start(pins);
        await run.Service.StartDownload();
        await WaitFor(run.Service, s => s.State != GpuState.Downloading);

        Assert.Equal(GpuRemoveResult.Removed, await run.Service.Remove());
        Assert.Equal(GpuState.Available, run.Service.Status().State);
        Assert.False(Directory.Exists(new GpuRuntimeFolder(_data).InstallDirectory(pins)));
    }

    [Fact]
    public async Task Offer_NeedsMoreThan1000AudioFiles_AUsableGpu_AndNoNo()
    {
        var pins = Pins(("a", Zip(("lib/a.so", "AAAA"))));
        var music = Path.Combine(_data, "music");
        Directory.CreateDirectory(Path.Combine(music, "album"));
        for (var i = 0; i < 1000; i++) await File.WriteAllTextAsync(Path.Combine(music, "album", $"{i}.flac"), "");
        await File.WriteAllTextAsync(Path.Combine(music, "cover.jpg"), "");

        await using var run = await Started(pins);
        Assert.False(run.Service.ShouldOffer([music]));
        await File.WriteAllTextAsync(Path.Combine(music, "1000.MP3"), "");
        Assert.True(run.Service.ShouldOffer([music]));

        await using (var noGpu = Start(pins, devices: []))
            Assert.False(noGpu.Service.ShouldOffer([music]));

        var library = await AddLibrary(held: true);
        await run.Service.Decline();
        Assert.True(_offer.Declined);
        Assert.False(run.Service.ShouldOffer([music]));
        Assert.False(await IsHeld(library));
        Assert.Equal(library.Id, (await NextScan()).Library.Id);
    }

    [Fact]
    public async Task Decline_QueuesTheScanBeforeTheHoldEnds()
    {
        await using var run = await Started(Pins(("a", Zip(("lib/a.so", "AAAA")))));
        var library = await AddLibrary(held: true);

        await run.Service.Decline();

        // A client reading the folders in between sees "held" or "waiting", never neither
        var (job, held) = Assert.Single(_queued.Seen);
        Assert.Equal(library.Id, job.Library.Id);
        Assert.True(held);
        Assert.True(job.ReleasedFromHold);
        Assert.False(await IsHeld(library));
    }

    // --- helpers ---

    private sealed record Run(GpuRuntimeService Service, CancellationTokenSource Stop, Task Loop) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Stop.CancelAsync();
            await Loop;
            Stop.Dispose();
        }
    }

    private Run Start(GpuRuntimePins pins, long? freeSpace = null, NvidiaDevice[]? devices = null, LoaderSnapshot? loader = null)
    {
        var service = new GpuRuntimeService(new HttpClient(_http), pins, Platform, new GpuRuntimeFolder(_data),
            new FakeDriver(devices ?? [new NvidiaDevice("NVIDIA GeForce RTX 3080", 13000, 86)]), _offer,
            _services.GetRequiredService<IServiceScopeFactory>(), NullLogger<GpuRuntimeService>.Instance,
            _ => freeSpace ?? long.MaxValue, () => loader ?? new LoaderSnapshot(false, OnnxRuntimeBuild.Cpu, false));
        var stop = new CancellationTokenSource();
        return new Run(service, stop, service.RunAsync(stop.Token));
    }

    private async Task<Run> Started(GpuRuntimePins pins)
    {
        var run = Start(pins);
        await run.Service.Ready.WaitAsync(TimeSpan.FromSeconds(10));
        return run;
    }

    private static async Task<GpuStatus> WaitFor(GpuRuntimeService service, Func<GpuStatus, bool> done)
    {
        for (var i = 0; i < 500; i++)
        {
            var status = service.Status();
            if (done(status)) return status;
            await Task.Delay(20);
        }

        throw new TimeoutException($"Still {service.Status().State}");
    }

    private async Task<MusicLibrary> AddLibrary(bool held)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var library = new MusicLibrary { LibraryPath = "/music/" + Guid.NewGuid(), AudioFiles = [], ScanHeld = held };
        context.MusicLibraries.Add(library);
        await context.SaveChangesAsync();
        return library;
    }

    private async Task<bool> IsHeld(MusicLibrary library)
    {
        await using var scope = _services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        return await context.MusicLibraries.Where(l => l.Id == library.Id).Select(l => l.ScanHeld).SingleAsync();
    }

    private async Task<ScanJob> NextScan()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await _services.GetRequiredService<IScanChannel>().GetReader().ReadAsync(timeout.Token);
    }

    /// <summary>Pins for linux-x64 with one zip per archive, each served by the fake handler.</summary>
    private GpuRuntimePins Pins(params (string Name, Archive Archive)[] archives)
    {
        var list = archives.Select(a =>
        {
            var url = $"https://example.test/{a.Name}.zip";
            _http.Serve(url, a.Archive.Bytes);
            return new GpuArchive(a.Name, a.Name.ToUpperInvariant(), "Does a thing.", "NVIDIA", "example.test", url,
                a.Archive.Bytes.Length, Sha(a.Archive.Bytes), "zip", a.Archive.Files);
        }).ToList();
        var installed = list.Sum(a => a.Files.Sum(f => f.Size));
        var platform = new GpuPlatformPins(list.Sum(a => a.Size), installed, installed + list.Max(a => a.Size),
            "a.so", [], list);
        return new GpuRuntimePins("1.32.0", "13.0.2", "9.29.0", 13000, "580", 75,
            new Dictionary<string, GpuPlatformPins> { [Platform] = platform });
    }

    private sealed record Archive(byte[] Bytes, List<GpuFile> Files);

    private static Archive Zip(params (string Path, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                writer.Write(content);
            }

            // A file the pins don't list: never extracted.
            using var extra = new StreamWriter(zip.CreateEntry("include/extra.h").Open());
            extra.Write("// skipped");
        }

        var files = entries.Select(e =>
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(e.Content);
            return new GpuFile(e.Path, Path.GetFileName(e.Path), bytes.Length, Sha(bytes));
        }).ToList();
        return new Archive(stream.ToArray(), files);
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private sealed class FakeDriver(NvidiaDevice[] devices) : INvidiaDriver
    {
        public IReadOnlyList<NvidiaDevice> Devices() => devices;
    }

    private sealed class FakeOffer : IGpuOfferSettings
    {
        public bool Declined { get; private set; }

        public void Decline() => Declined = true;
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _bodies = [];
        private readonly HashSet<string> _failing = [];
        private readonly HashSet<string> _stalling = [];

        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Serve(string url, byte[] body) => _bodies[url] = body;

        public void Replace(string url, Archive archive) => _bodies[url] = archive.Bytes;

        public void Fail(string url) => _failing.Add(url);

        public void Stall(string url) => _stalling.Add(url);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            if (_failing.Contains(url)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            HttpContent content = _stalling.Contains(url)
                ? new StreamContent(new StallingStream(_bodies[url], Stalled))
                : new ByteArrayContent(_bodies[url]);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>Sends the first byte, then waits until cancelled, as a stalled connection.</summary>
    private sealed class StallingStream(byte[] body, TaskCompletionSource stalled) : Stream
    {
        private bool _sent;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sent)
            {
                _sent = true;
                buffer.Span[0] = body[0];
                return 1;
            }

            stalled.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
