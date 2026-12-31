using System.Text.Json.Nodes;
using Coral.Configuration.Models;

namespace Coral.Configuration.Migrator;

/// <summary>
/// Migrates configuration from v7 to v8. Listen's Address is always an IP address now, and LocalNetworkOnly says who may
/// connect. "Network" becomes 0.0.0.0 and "ThisComputer" 127.0.0.1, with LocalNetworkOnly on. An IP address stays, with
/// LocalNetworkOnly off: it let every device in before.
/// </summary>
internal class ConfigMigrator7 : IConfigurationMigrator
{
    public int TargetVersion => 7;
    public int DestinationVersion => 8;

    public void Migrate(JsonNode config)
    {
        var root = config.AsObject();
        if (ConfigMigrator4.FindKey(root, "Listen") is { } name && root[name] is JsonObject listen
            && ConfigMigrator4.FindKey(listen, "Address") is { } key
            && listen[key] is JsonValue value && value.TryGetValue<string>(out var address))
        {
            var ip = address.Trim().ToLowerInvariant() switch
            {
                "network" => "0.0.0.0",
                "thiscomputer" => "127.0.0.1",
                _ => null,
            };
            if (ip != null)
                listen[key] = ip;
            else if (ConfigMigrator4.FindKey(listen, nameof(ListenSettings.LocalNetworkOnly)) is null)
                listen[nameof(ListenSettings.LocalNetworkOnly)] = false;
        }

        ConfigMigrator4.AddMissing(root, "Listen", new ListenSettings());
        config["ConfigVersion"] = DestinationVersion;
    }
}
