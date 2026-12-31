using System.Text.Json;
using System.Text.Json.Nodes;
using Coral.Configuration.Models;

namespace Coral.Configuration.Migrator;

/// <summary>
/// Migrates configuration from v4 to v5.
/// Writes the settings added after v4 without a new version, so config.json shows them:
/// - FileWatcher: DebounceSeconds
/// - Inference: CpuMemoryArena, Device, GpuOfferDeclined
/// - Transcoding: MaxConcurrentJobs, AbandonedStreamSeconds
/// - Auth: LocalNetworkSignIn, TrustedHostNames, TrustedOrigins, AllowHttpCookies
/// - UpdateCheck: Enabled
/// It only adds: a value already in the file stays as it is, and keys Coral doesn't know stay.
/// The defaults come from the model: a missing key already meant the model's default, so the file now says what the
/// server used. MaxConcurrentJobs depends on the machine, so it can't be typed here anyway.
/// </summary>
internal class ConfigMigrator4 : IConfigurationMigrator
{
    public int TargetVersion => 4;
    public int DestinationVersion => 5;

    public void Migrate(JsonNode config)
    {
        var root = config.AsObject();
        AddMissing(root, "FileWatcher", new FileWatcherSettings());
        AddMissing(root, "Inference", new InferenceSettings());
        AddMissing(root, "Transcoding", new TranscodingSettings());
        AddMissing(root, "Auth", new AuthSettings());
        AddMissing(root, "UpdateCheck", new UpdateCheckSettings());

        config["ConfigVersion"] = DestinationVersion;
    }

    /// <summary>Adds the section's settings that the file doesn't have. Keys match without case, as Coral reads them.</summary>
    internal static void AddMissing<T>(JsonObject root, string sectionName, T defaults)
    {
        var defaultValues = JsonSerializer.SerializeToNode(defaults)!.AsObject();
        var name = FindKey(root, sectionName);
        if (name is null || root[name] is null)
        {
            root[name ?? sectionName] = defaultValues;
            return;
        }

        if (root[name] is not JsonObject section)
            return; // Not a section: leave the value as it is.

        foreach (var (key, value) in defaultValues)
        {
            if (FindKey(section, key) is null)
                section[key] = value?.DeepClone();
        }
    }

    internal static string? FindKey(JsonObject obj, string key) =>
        obj.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
}
