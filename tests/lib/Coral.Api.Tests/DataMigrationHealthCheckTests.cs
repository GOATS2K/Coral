using Coral.Api.Workers;
using Coral.Services.DataMigrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>The health line for a stuck data migration.</summary>
public class DataMigrationHealthCheckTests
{
    private static async Task<string?> Line(DataMigrationFailure failure)
    {
        var status = new DataMigrationStatus();
        status.Fail(failure);
        var result = await new DataMigrationHealthCheck(status).CheckHealthAsync(new HealthCheckContext());
        Assert.Equal(HealthStatus.Degraded, result.Status);
        return result.Description;
    }

    [Fact]
    public async Task OneMigration_NamesItsStep() =>
        Assert.Equal("Coral couldn’t update its data (step 2026_12_06_01_A). Check the server log.",
            await Line(new DataMigrationFailure("2026_12_06_01_A", "Check the server log.")));

    [Fact]
    public async Task Runner_HasNoStep() =>
        Assert.Equal("Coral couldn’t update its data. Check the server log.",
            await Line(new DataMigrationFailure(DataMigrationWorker.RunnerId, "Check the server log.")));
}
