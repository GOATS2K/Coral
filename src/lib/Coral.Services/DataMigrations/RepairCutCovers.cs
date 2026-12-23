using Coral.Database;
using Coral.Services.Indexer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Fixes the covers Coral saved black, or black below the top, when ATL read their picture only in part (see
/// <see cref="CoverRepair"/>). Albums whose files aren't there wait on a list, and each scan checks them again.
/// </summary>
public class RepairCutCovers : IDataMigration
{
    public string Id => "2026_12_23_02_RepairCutCovers";

    public string Description => "Fix covers that are black or cut off";

    public Task Run(IServiceProvider services, CancellationToken cancellationToken) =>
        new CoverRepair(
                services.GetRequiredService<CoralDbContext>(),
                services.GetRequiredService<IArtworkService>(),
                services.GetRequiredService<ILogger<RepairCutCovers>>())
            .CheckAll(cancellationToken);
}
