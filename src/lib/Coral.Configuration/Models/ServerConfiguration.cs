using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Coral.Configuration.Models;

public class ServerConfiguration
{
    public const int CurrentVersion = 8;

    public int ConfigVersion { get; set; } = CurrentVersion;
    public PathSettings Paths { get; set; } = new();
    public FileWatcherSettings FileWatcher { get; set; } = new();
    public JwtSettings Jwt { get; set; } = new();
    public InferenceSettings Inference { get; set; } = new();
    public TranscodingSettings Transcoding { get; set; } = new();
    public ScheduledTaskSettings ScheduledTasks { get; set; } = new();
    public AuthSettings Auth { get; set; } = new();
    public UpdateCheckSettings UpdateCheck { get; set; } = new();
    public ListenSettings Listen { get; set; } = new();
    public LastFmSettings LastFm { get; set; } = new();
}

public class FileWatcherSettings
{
    public int DebounceSeconds { get; set; } = 5;
}

public class JwtSettings
{
    public string Secret { get; set; } = GenerateSecret();
    public int SessionExpirationDays { get; set; } = 30;

    private static string GenerateSecret()
    {
        // Generate a 256-bit (32 bytes) cryptographically secure secret
        var bytes = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes);
    }
}

public class InferenceSettings
{
    /// <summary>
    /// How many tracks are analysed at once for embeddings. Each one keeps about one core busy and needs about
    /// 1 MB of its own buffers, plus the model's working memory while it runs, and starts an ffmpeg process to decode.
    /// Default: <see cref="DefaultConcurrentInstances"/> for this machine. Only new installs get it: a value already
    /// in the configuration file stays as it is.
    /// </summary>
    public int MaxConcurrentInstances { get; set; } =
        DefaultConcurrentInstances(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    /// <summary>
    /// Half the logical processors, but no more than one per 512 MB of memory, and at least 1. Measured on a
    /// 10-core, 20-thread CPU: 10 at once analysed a track every 321 ms, 91 % of the best rate (292 ms at 14; 20 at
    /// once was no faster), against 601 ms at 4; the other half is left for playback, transcoding and ffmpeg.
    /// </summary>
    /// <param name="memoryBytes">The computer's memory. In a container with a memory limit, .NET gives 75 % of the limit.</param>
    public static int DefaultConcurrentInstances(int processorCount, long memoryBytes) =>
        (int)Math.Max(1, Math.Min(processorCount / 2, memoryBytes / MemoryPerInstance));

    private const long MemoryPerInstance = 512L * 1024 * 1024;

    /// <summary>
    /// ONNX Runtime's CPU memory arena. On, each concurrent analysis keeps the largest allocation it ever made
    /// (about 1 GB committed after 10 at once); off, memory goes back after each model call.
    /// Default: false, pending a full library re-scan with each setting.
    /// </summary>
    public bool CpuMemoryArena { get; set; }

    /// <summary>
    /// Where the models run. Auto: on a GPU when ONNX Runtime has a GPU provider that works, else on the CPU. Gpu: the
    /// same, with a warning when it falls back. Cpu: never tries a GPU. A GPU that fails never stops analysis.
    /// Default: Auto.
    /// </summary>
    public InferenceDevice Device { get; set; } = InferenceDevice.Auto;

    /// <summary>
    /// The admin said No when Coral offered to download the GPU files before a scan. Coral doesn't offer again;
    /// Settings › Sound analysis still has the option. Default: false.
    /// </summary>
    public bool GpuOfferDeclined { get; set; }
}

/// <summary>Where the analysis models run (<see cref="InferenceSettings.Device"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InferenceDevice>))]
public enum InferenceDevice
{
    Auto,
    Cpu,
    Gpu,
}

public class TranscodingSettings
{
    /// <summary>
    /// How many transcodes (stream encodes and download conversions) run at once.
    /// One transcode keeps about one core busy (measured 1.0–1.25 with FFmpeg's FLAC, ALAC and AAC encoders).
    /// Playback is served first; downloads use the workers playback leaves free.
    /// Default: one per CPU thread. A lower value has no effect: the transcoder never runs fewer than that at once,
    /// so a listener doesn't wait for someone else's transcode while the CPU has threads free.
    /// </summary>
    public int MaxConcurrentJobs { get; set; } = Environment.ProcessorCount;

    /// <summary>
    /// A stream encode still running after its listener has fetched nothing for this long is stopped.
    /// Default: 60.
    /// </summary>
    public int AbandonedStreamSeconds { get; set; } = 60;
}

public class ScheduledTaskSettings
{
    /// <summary>
    /// Whether to run a full library scan when the application starts.
    /// Default: true
    /// </summary>
    public bool ScanOnStartup { get; set; } = true;

    /// <summary>
    /// Interval in minutes between periodic full library scans.
    /// Set to 0 to disable periodic scans.
    /// Default: 60 (1 hour)
    /// </summary>
    public int LibraryScanIntervalMinutes { get; set; } = 60;
}

public class AuthSettings
{
    /// <summary>
    /// Clients on this machine, the local network or Tailscale sign in as the server's owner without a password
    /// (POST /api/auth/local). Turn off on networks shared with people who shouldn't have the owner's access.
    /// </summary>
    public bool LocalNetworkSignIn { get; set; } = true;

    /// <summary>
    /// Host names that may sign in without a password, besides IP addresses and localhost, e.g. "saturn" or
    /// "saturn.tailnet.ts.net". Only names whose DNS you control: any other name could be pointed at this server.
    /// </summary>
    public List<string> TrustedHostNames { get; set; } = [];

    /// <summary>
    /// Web origins whose pages may sign in without a password, e.g. "https://coral.example.com". Pages on this
    /// machine and on the server's own address are always trusted.
    /// </summary>
    public List<string> TrustedOrigins { get; set; } = [];

    /// <summary>
    /// Lets browsers stay signed in over plain http from any address. Browsers on the local network or Tailscale
    /// can already do that, and https works from anywhere, so only test servers need it. Default: false.
    /// </summary>
    public bool AllowHttpCookies { get; set; }
}

public class UpdateCheckSettings
{
    /// <summary>
    /// Once a day, read the newest Coral release from GitHub and show it in Settings › About (GET /api/version's
    /// latest). Only a Release build outside the Development environment checks. Default: true.
    /// </summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Where the standalone server answers. --urls, ASPNETCORE_URLS and ASPNETCORE_HTTP_PORTS win over it (the Docker image
/// sets ASPNETCORE_URLS). The server inside Coral Desktop has no network port and ignores it.
/// </summary>
public class ListenSettings
{
    /// <summary>
    /// The IP address: "0.0.0.0" for every IPv4 address of this computer (the default), "127.0.0.1" for this computer
    /// only, or one address of this computer, e.g. "192.168.1.20".
    /// </summary>
    public string Address { get; set; } = "0.0.0.0";

    /// <summary>The TCP port. Default: 5000.</summary>
    public int Port { get; set; } = 5000;

    /// <summary>Only devices on a local network or Tailscale may connect, whatever the address. Default: true.</summary>
    public bool LocalNetworkOnly { get; set; } = true;
}

/// <summary>
/// An API account of your own at Last.fm (last.fm/api/account/create). Both empty: Coral's own, which only releases have.
/// </summary>
public class LastFmSettings
{
    public string ApiKey { get; set; } = "";
    public string SharedSecret { get; set; } = "";
}
