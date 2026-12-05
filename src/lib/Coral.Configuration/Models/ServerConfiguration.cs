using System.Security.Cryptography;

namespace Coral.Configuration.Models;

public class ServerConfiguration
{
    public const int CurrentVersion = 4;

    public int ConfigVersion { get; set; } = CurrentVersion;
    public PathSettings Paths { get; set; } = new();
    public FileWatcherSettings FileWatcher { get; set; } = new();
    public JwtSettings Jwt { get; set; } = new();
    public InferenceSettings Inference { get; set; } = new();
    public TranscodingSettings Transcoding { get; set; } = new();
    public ScheduledTaskSettings ScheduledTasks { get; set; } = new();
    public AuthSettings Auth { get; set; } = new();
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
    /// Maximum number of concurrent Essentia CLI instances for audio embedding extraction.
    /// Default: 4 (conservative to avoid memory issues)
    /// </summary>
    public int MaxConcurrentInstances { get; set; } = 4;
}

public class TranscodingSettings
{
    /// <summary>
    /// How many transcodes (stream encodes and download conversions) run at once.
    /// One transcode keeps about one core busy (measured 1.0–1.25 with FFmpeg's FLAC, ALAC and AAC encoders).
    /// Playback is served first; downloads use the workers playback leaves free.
    /// Default: half the CPU cores, at least 1.
    /// </summary>
    public int MaxConcurrentJobs { get; set; } = Math.Max(1, Environment.ProcessorCount / 2);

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
}
