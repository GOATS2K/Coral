using System.Text.Json.Nodes;
using Coral.Configuration.Models;

namespace Coral.Configuration.Migrator;

/// <summary>Migrates configuration from v6 to v7. Adds LastFm (ApiKey, SharedSecret), both empty.</summary>
internal class ConfigMigrator6 : IConfigurationMigrator
{
    public int TargetVersion => 6;
    public int DestinationVersion => 7;

    public void Migrate(JsonNode config)
    {
        ConfigMigrator4.AddMissing(config.AsObject(), "LastFm", new LastFmSettings());
        config["ConfigVersion"] = DestinationVersion;
    }
}
