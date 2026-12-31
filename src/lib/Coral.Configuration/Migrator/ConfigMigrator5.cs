using System.Text.Json.Nodes;

namespace Coral.Configuration.Migrator;

/// <summary>
/// Migrates configuration from v5 to v6. Adds Listen (Address, Port) with v6's defaults: an existing install
/// answers on the network after the update, as a new one does. A value already in the file stays as it is.
/// </summary>
internal class ConfigMigrator5 : IConfigurationMigrator
{
    public int TargetVersion => 5;
    public int DestinationVersion => 6;

    public void Migrate(JsonNode config)
    {
        ConfigMigrator4.AddMissing(config.AsObject(), "Listen", new { Address = "Network", Port = 5000 });
        config["ConfigVersion"] = DestinationVersion;
    }
}
