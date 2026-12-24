using System.Text.Json.Nodes;
using Coral.Configuration.Models;

namespace Coral.Configuration.Migrator;

/// <summary>
/// Migrates configuration from v5 to v6. Adds Listen (Address, Port) with the model's defaults: an existing install
/// answers on the network after the update, as a new one does. A value already in the file stays as it is.
/// </summary>
internal class ConfigMigrator5 : IConfigurationMigrator
{
    public int TargetVersion => 5;
    public int DestinationVersion => 6;

    public void Migrate(JsonNode config)
    {
        ConfigMigrator4.AddMissing(config.AsObject(), "Listen", new ListenSettings());
        config["ConfigVersion"] = DestinationVersion;
    }
}
