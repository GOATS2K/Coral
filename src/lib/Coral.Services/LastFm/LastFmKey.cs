using System.Reflection;
using Coral.Configuration.Models;

namespace Coral.Services.LastFm;

/// <summary>
/// Coral's key at Last.fm: the configured one, else the one the release was built with (Directory.Build.targets), else
/// none. A class with no ToString: the secret never gets into a log.
/// </summary>
public sealed class LastFmKey(string? apiKey, string? sharedSecret)
{
    public string ApiKey { get; } = apiKey ?? "";
    public string SharedSecret { get; } = sharedSecret ?? "";
    public bool Exists => ApiKey.Length > 0 && SharedSecret.Length > 0;

    public static LastFmKey Of(LastFmSettings? configured, Assembly build)
    {
        var own = new LastFmKey(configured?.ApiKey, configured?.SharedSecret);
        if (own.Exists) return own;
        var metadata = build.GetCustomAttributes<AssemblyMetadataAttribute>().ToLookup(a => a.Key, a => a.Value);
        return new LastFmKey(metadata["LastFmApiKey"].FirstOrDefault(), metadata["LastFmSharedSecret"].FirstOrDefault());
    }
}
