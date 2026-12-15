using Coral.Services.DataMigrations;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Coral.Api.Workers;

/// <summary>
/// Runs the pending data migrations once at startup, after the schema migrations; scans wait until it's done.
/// </summary>
public class DataMigrationWorker : BackgroundService
{
    /// <summary>The failure id when the runner itself fails, before any one migration runs.</summary>
    public const string RunnerId = "(runner)";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly DataMigrationStatus _status;
    private readonly ILogger<DataMigrationWorker> _logger;

    public DataMigrationWorker(IServiceScopeFactory scopeFactory, DataMigrationStatus status, ILogger<DataMigrationWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _status = status;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DataMigrationRunner>().RunPending(scope.ServiceProvider, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _status.Fail(new DataMigrationFailure(RunnerId, "Check the server log."));
            _logger.LogError(ex, "Data migrations couldn't run");
        }
        finally
        {
            _status.Complete();
        }
    }
}

/// <summary>Degraded while a data migration is stuck: its Id and fixed reason (the endpoint is anonymous).</summary>
public class DataMigrationHealthCheck(DataMigrationStatus status) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(status.Failure is { } failure
            ? HealthCheckResult.Degraded(failure.Id == DataMigrationWorker.RunnerId
                ? $"Coral couldn’t update its data. {failure.Reason}"
                : $"Coral couldn’t update its data (step {failure.Id}). {failure.Reason}")
            : HealthCheckResult.Healthy());
}
