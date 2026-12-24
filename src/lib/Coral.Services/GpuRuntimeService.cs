using System.Security.Cryptography;
using System.Threading.Channels;
using Coral.Database;
using Coral.Inference.GpuRuntime;
using Coral.Services.ChannelWrappers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services;

public enum GpuState
{
    /// <summary>No GPU Coral can use: Settings hides the option.</summary>
    None,
    DriverTooOld,
    Available,
    Downloading,

    /// <summary>The files are installed. They load at the next start.</summary>
    RestartNeeded,
    InUse,

    /// <summary>The GPU build loaded, but PR #210's check put analysis on the CPU (the reason is in the log).</summary>
    NotUsed,
    Failed,

    /// <summary>Remove waits for a restart: the GPU build is loaded.</summary>
    RemoveRestart,
}

public enum GpuFailure
{
    /// <summary>The network, an HTTP error, or the server stopping.</summary>
    Download,
    Checksum,
    Space,
}

/// <summary>The archive being downloaded: its title, its place in the list, and its own progress.</summary>
public sealed record GpuProgress(string Item, int Index, int Count, long DoneBytes, long TotalBytes);

public sealed record GpuStatus(
    GpuState State,
    string? Gpu,
    string MinDriver,
    long DownloadBytes,
    IReadOnlyList<GpuArchive> Files,
    GpuProgress? Download,
    GpuFailure? Reason,
    bool BuiltIn = false);

/// <summary>What the loader decided at start, for the status.</summary>
public sealed record LoaderSnapshot(bool GpuChosenAtStart, OnnxRuntimeBuild Build, bool? AnalysisOnGpu)
{
    public static LoaderSnapshot Current() => new(
        OnnxRuntimeLoader.Choice?.Gpu == true, OnnxRuntimeLoader.Build, OnnxRuntimeLoader.AnalysisOnGpu);
}

/// <summary>Whether the admin said No to the GPU offer. Kept in the config file.</summary>
public interface IGpuOfferSettings
{
    bool Declined { get; }
    void Decline();
}

public enum GpuRemoveResult
{
    Removed,

    /// <summary>The GPU build is loaded: the files go at the next start.</summary>
    AtRestart,

    /// <summary>Refused: a download runs. Cancel it first.</summary>
    Downloading,
}

public enum GpuStartResult
{
    Started,
    NotUsable,

    /// <summary>Already downloading or installed.</summary>
    Busy,
}

/// <summary>
/// The GPU files: detection, download, removal, and the scans held for the GPU offer. One loop owns the state; it
/// reads commands from a channel. A download runs beside it and reports progress; when it ends it posts its result
/// back to the loop.
/// </summary>
public sealed class GpuRuntimeService
{
    /// <summary>The offer shows when a new folder has more audio files than this.</summary>
    public const int OfferMinTracks = 1000;

    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly GpuRuntimePins _pins;
    private readonly string? _platform;
    private readonly GpuPlatformPins? _platformPins;
    private readonly GpuRuntimeFolder _folder;
    private readonly INvidiaDriver _driver;
    private readonly IGpuOfferSettings _offerSettings;
    private readonly IServiceScopeFactory _scopes;
    private readonly Func<string, long> _freeSpace;
    private readonly Func<LoaderSnapshot> _loader;
    private readonly ILogger<GpuRuntimeService> _logger;
    private readonly Channel<Command> _commands = Channel.CreateUnbounded<Command>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lazy<GpuDetection> _detection;
    private readonly string? _builtInGpu;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once the loop has released the scans held before this start.</summary>
    public Task Ready => _ready.Task;

    // Written by the loop only.
    private volatile Phase _phase = Phase.Idle;

    // Written by the running download only.
    private volatile GpuProgress? _progress;

    public GpuRuntimeService(HttpClient http, GpuRuntimePins pins, string? platform, GpuRuntimeFolder folder,
        INvidiaDriver driver, IGpuOfferSettings offerSettings, IServiceScopeFactory scopes,
        ILogger<GpuRuntimeService> logger, Func<string, long>? freeSpace = null, Func<LoaderSnapshot>? loader = null,
        string? builtInGpu = null)
    {
        _builtInGpu = builtInGpu;
        _http = http;
        _pins = pins;
        _platform = platform;
        _platformPins = pins.For(platform);
        _folder = folder;
        _driver = driver;
        _offerSettings = offerSettings;
        _scopes = scopes;
        _logger = logger;
        _freeSpace = freeSpace ?? (path => new DriveInfo(Path.GetFullPath(path)).AvailableFreeSpace);
        _loader = loader ?? LoaderSnapshot.Current;
        _detection = new Lazy<GpuDetection>(() => NvidiaGpu.Detect(_driver, _pins, _platform));
    }

    public GpuDetection Detection => _detection.Value;

    public GpuStatus Status()
    {
        // An Apple Silicon GPU: CoreML is in the ONNX Runtime Coral ships, so there are no files to get or remove.
        if (_builtInGpu != null)
            return new GpuStatus(_loader().AnalysisOnGpu == false ? GpuState.NotUsed : GpuState.InUse, _builtInGpu,
                _pins.MinDriver, 0, [], null, null, BuiltIn: true);

        var detection = Detection;
        var files = _platformPins?.Archives ?? [];
        var download = _platformPins?.DownloadBytes ?? 0;
        GpuStatus Make(GpuState state, GpuProgress? progress = null, GpuFailure? reason = null) =>
            new(state, detection.Gpu, _pins.MinDriver, download, files, progress, reason);

        if (detection.Support == GpuSupport.None) return Make(GpuState.None);
        if (detection.Support == GpuSupport.DriverTooOld) return Make(GpuState.DriverTooOld);

        switch (_phase)
        {
            case Phase.RemovePendingPhase:
                return Make(GpuState.RemoveRestart);
            case Phase.DownloadingPhase:
                return Make(GpuState.Downloading, _progress);
            case Phase.FailedPhase failed:
                return Make(GpuState.Failed, reason: failed.Reason);
        }

        if (_folder.Check(_pins, _platform).State != InstallState.Installed) return Make(GpuState.Available);
        var loader = _loader();
        if (!loader.GpuChosenAtStart) return Make(GpuState.RestartNeeded);
        return loader.Build == OnnxRuntimeBuild.Cpu || loader.AnalysisOnGpu == false
            ? Make(GpuState.NotUsed)
            : Make(GpuState.InUse);
    }

    /// <summary>
    /// Whether to ask before scanning new folders: a usable GPU with no files yet, not said No to, and more than
    /// <see cref="OfferMinTracks"/> audio files in all of them together.
    /// </summary>
    public bool ShouldOffer(IReadOnlyList<string> folders)
    {
        if (_offerSettings.Declined || Status().State != GpuState.Available) return false;
        var count = 0;
        foreach (var folder in folders)
        {
            count += CountAudioFiles(folder, OfferMinTracks + 1 - count);
            if (count > OfferMinTracks) return true;
        }
        return false;
    }

    /// <summary>Audio files in <paramref name="folder"/> and below, counting up to <paramref name="limit"/>.</summary>
    public static int CountAudioFiles(string folder, int limit)
    {
        var count = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            if (!Indexer.DirectoryScanner.IsAudioPath(file)) continue;
            if (++count >= limit) break;
        }

        return count;
    }

    public async Task<GpuStartResult> StartDownload() => await Send<GpuStartResult>(new StartCommand());

    public async Task CancelDownload() => await Send<bool>(new CancelCommand());

    public async Task<GpuRemoveResult> Remove() => await Send<GpuRemoveResult>(new RemoveCommand());

    /// <summary>No to the offer: remembered, and the held scans run now on the CPU. Runs in the loop.</summary>
    public async Task Decline() => await Send<bool>(new DeclineCommand());

    /// <summary>The folders whose scans wait, in the database.</summary>
    public async Task<int> HeldScanCount()
    {
        await using var scope = _scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        return await context.MusicLibraries.CountAsync(l => l.ScanHeld);
    }

    /// <summary>
    /// Lets every held folder scan: a scan is queued and the flag cleared. Called from the loop only, which is the only
    /// place that clears the flag, so a folder never gets two scans. The scan is queued first: a client reading the
    /// folders in between sees it held or waiting, never neither (an empty Home said "Add your music"). The job is
    /// marked ReleasedFromHold, so the worker runs it even if it takes it before the flag is cleared. When the update
    /// finds no folder (removed meanwhile), the worker ends that scan as it ends any scan of a folder that is gone.
    /// </summary>
    private async Task ReleaseHeldScans()
    {
        await using var scope = _scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var scans = scope.ServiceProvider.GetRequiredService<IScanChannel>();
        var held = await context.MusicLibraries.AsNoTracking().Where(l => l.ScanHeld).ToListAsync();
        foreach (var library in held)
        {
            library.ScanHeld = false;
            await scans.Queue(new ScanJob(library, RequestId: Guid.NewGuid(), Trigger: ScanTrigger.LibraryAdded,
                ReleasedFromHold: true));
            await context.MusicLibraries
                .Where(l => l.Id == library.Id && l.ScanHeld)
                .ExecuteUpdateAsync(u => u.SetProperty(l => l.ScanHeld, false));
            _logger.LogInformation("Scan of {Path} starts", library.LibraryPath);
        }
    }

    /// <summary>
    /// The loop. At start, the scans held before a restart run: after a finished download the GPU build is loaded
    /// now; after a stopped one they run on the CPU.
    /// </summary>
    public async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ReleaseHeldScans();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Couldn't start the held scans");
        }

        _ready.TrySetResult();

        CancellationTokenSource? download = null;
        try
        {
            await foreach (var command in _commands.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    switch (command)
                    {
                        case StartCommand start:
                            start.Reply.TrySetResult(Start(ref download, stoppingToken));
                            break;
                        case CancelCommand cancel:
                            download?.Cancel();
                            cancel.Reply.TrySetResult(true);
                            break;
                        case RemoveCommand remove:
                            remove.Reply.TrySetResult(await RemoveFiles(download != null));
                            break;
                        case DeclineCommand decline:
                            _offerSettings.Decline();
                            await ReleaseHeldScans();
                            decline.Reply.TrySetResult(true);
                            break;
                        case FinishedCommand finished:
                            download?.Dispose();
                            download = null;
                            _progress = null;
                            await Finish(finished);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "GPU files: {Command} failed", command.GetType().Name);
                    command.Fail(ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            download?.Cancel();
        }
    }

    private GpuStartResult Start(ref CancellationTokenSource? download, CancellationToken stoppingToken)
    {
        var state = Status().State;
        if (_builtInGpu != null || state is GpuState.None or GpuState.DriverTooOld) return GpuStartResult.NotUsable;
        // One download at a time: the phase says so, and so does a download the loop hasn't heard finish yet.
        if (state is not (GpuState.Available or GpuState.Failed) || download != null) return GpuStartResult.Busy;

        download = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        _phase = Phase.Downloading;
        var token = download.Token;
        _ = Task.Run(async () =>
        {
            var result = await DownloadAll(token);
            await _commands.Writer.WriteAsync(new FinishedCommand(result), CancellationToken.None);
        }, CancellationToken.None);
        return GpuStartResult.Started;
    }

    /// <summary>
    /// Removes the files, now or at the next start. Scans held for the restart after a download run now: the files they
    /// waited for are going.
    /// </summary>
    private async Task<GpuRemoveResult> RemoveFiles(bool downloading)
    {
        // A running download owns the staging folder and the phase: Remove waits for Cancel.
        if (downloading || _phase is Phase.DownloadingPhase) return GpuRemoveResult.Downloading;

        GpuRemoveResult result;
        if (_loader().GpuChosenAtStart || !_folder.RemoveNow())
        {
            _folder.MarkForRemoval();
            _phase = Phase.RemovePending;
            result = GpuRemoveResult.AtRestart;
        }
        else
        {
            _phase = Phase.Idle;
            result = GpuRemoveResult.Removed;
        }

        await ReleaseHeldScans();
        return result;
    }

    private async Task Finish(FinishedCommand finished)
    {
        switch (finished.Result)
        {
            case DownloadResult.Done:
                // The held scans wait for the restart: no analysis on the CPU before the GPU build loads.
                _phase = Phase.Idle;
                _logger.LogInformation("The GPU files are installed. Restart Coral to use them");
                break;
            // The scans are released first: once the status says so, they are queued.
            case DownloadResult.Cancelled:
                await ReleaseHeldScans();
                _phase = Phase.Idle;
                break;
            case DownloadResult.Failed failed:
                await ReleaseHeldScans();
                _phase = new Phase.FailedPhase(failed.Reason);
                break;
        }
    }

    /// <summary>Downloads, checks and unpacks every archive into a staging folder, then installs it in one rename.</summary>
    private async Task<DownloadResult> DownloadAll(CancellationToken cancellationToken)
    {
        var pins = _platformPins!;
        string? staging = null;
        try
        {
            Directory.CreateDirectory(_folder.Root);
            // Files for another ONNX Runtime never load: their space counts for this download.
            _folder.RemoveOtherVersions(_pins);
            var free = _freeSpace(_folder.Root);
            if (free < pins.SpaceBytes)
            {
                _logger.LogWarning("Not enough space for the GPU files: {Free} bytes free, {Needed} needed", free, pins.SpaceBytes);
                return new DownloadResult.Failed(GpuFailure.Space);
            }

            staging = _folder.NewStaging();
            for (var i = 0; i < pins.Archives.Count; i++)
            {
                var archive = pins.Archives[i];
                var path = Path.Combine(staging, ".download");
                await DownloadArchive(archive, i + 1, pins.Archives.Count, path, cancellationToken);
                await ArchiveExtractor.ExtractAsync(path, archive, staging, cancellationToken);
                File.Delete(path);
            }

            GpuRuntimeFolder.WriteStamp(staging, _pins, _platform!);
            var install = _folder.InstallDirectory(_pins);
            if (Directory.Exists(install)) Directory.Delete(install, recursive: true);
            Directory.Move(staging, install);
            staging = null;
            return new DownloadResult.Done();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("The GPU download was cancelled");
            return new DownloadResult.Cancelled();
        }
        catch (GpuChecksumException ex)
        {
            _logger.LogError("A GPU file didn't match its pinned checksum: {Error}", ex.Message);
            return new DownloadResult.Failed(GpuFailure.Checksum);
        }
        catch (IOException ex) when (IsDiskFull(ex))
        {
            _logger.LogError("The disk is full: {Error}", ex.Message);
            return new DownloadResult.Failed(GpuFailure.Space);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The GPU download failed");
            return new DownloadResult.Failed(GpuFailure.Download);
        }
        finally
        {
            if (staging != null)
            {
                try
                {
                    Directory.Delete(staging, recursive: true);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("Couldn't delete {Staging}: {Error}", staging, ex.Message);
                }
            }
        }
    }

    private async Task DownloadArchive(GpuArchive archive, int index, int count, string path, CancellationToken cancellationToken)
    {
        _progress = new GpuProgress(archive.Title, index, count, 0, archive.Size);
        _logger.LogInformation("Downloading {Title} from {Url}", archive.Title, archive.Url);
        using var response = await _http.GetAsync(archive.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var output = File.Create(path);
        var buffer = new byte[1 << 20];
        long done = 0;
        var reported = DateTime.UtcNow;
        while (true)
        {
            // A stalled connection fails after a minute with no data.
            using var read = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            read.CancelAfter(ReadTimeout);
            int n;
            try
            {
                n = await body.ReadAsync(buffer, read.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException($"{archive.Title}: no data for {ReadTimeout.TotalSeconds} seconds.");
            }

            if (n == 0) break;
            hash.AppendData(buffer, 0, n);
            await output.WriteAsync(buffer.AsMemory(0, n), cancellationToken);
            done += n;
            if (done > archive.Size) throw new GpuChecksumException($"{archive.Title}: larger than the pinned {archive.Size} bytes.");
            if (DateTime.UtcNow - reported > TimeSpan.FromMilliseconds(250))
            {
                _progress = new GpuProgress(archive.Title, index, count, done, archive.Size);
                reported = DateTime.UtcNow;
            }
        }

        _progress = new GpuProgress(archive.Title, index, count, done, archive.Size);
        var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (done != archive.Size || sha != archive.Sha256)
            throw new GpuChecksumException($"{archive.Url}: {done} bytes, sha256 {sha}. Pinned: {archive.Size} bytes, sha256 {archive.Sha256}.");
    }

    private static bool IsDiskFull(IOException ex) =>
        ex.HResult is unchecked((int)0x80070070) or 28; // ERROR_DISK_FULL, ENOSPC

    private async Task<T> Send<T>(Command command)
    {
        await _commands.Writer.WriteAsync(command);
        return await ((Command<T>)command).Reply.Task;
    }

    private abstract record Phase
    {
        public static readonly Phase Idle = new IdlePhase();
        public static readonly Phase Downloading = new DownloadingPhase();
        public static readonly Phase RemovePending = new RemovePendingPhase();

        public sealed record IdlePhase : Phase;

        public sealed record DownloadingPhase : Phase;

        public sealed record RemovePendingPhase : Phase;

        public sealed record FailedPhase(GpuFailure Reason) : Phase;
    }

    private abstract record DownloadResult
    {
        public sealed record Done : DownloadResult;

        public sealed record Cancelled : DownloadResult;

        public sealed record Failed(GpuFailure Reason) : DownloadResult;
    }

    private abstract record Command
    {
        public virtual void Fail(Exception ex)
        {
        }
    }

    private abstract record Command<T> : Command
    {
        public TaskCompletionSource<T> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Fail(Exception ex) => Reply.TrySetException(ex);
    }

    private sealed record StartCommand : Command<GpuStartResult>;

    private sealed record CancelCommand : Command<bool>;

    private sealed record RemoveCommand : Command<GpuRemoveResult>;

    private sealed record DeclineCommand : Command<bool>;

    private sealed record FinishedCommand(DownloadResult Result) : Command;
}
