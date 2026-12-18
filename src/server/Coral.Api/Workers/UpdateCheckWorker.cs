using Coral.Api.Updates;
using Coral.Configuration.Models;
using Microsoft.Extensions.Options;

namespace Coral.Api.Workers;

/// <summary>Checks for a newer Coral release a minute after start, then once a day. The one writer of <see cref="UpdateCheck"/>.</summary>
public class UpdateCheckWorker(
    UpdateCheck check,
    IHostEnvironment environment,
    IOptions<ServerConfiguration> config,
    TimeProvider time,
    ILogger<UpdateCheckWorker> logger) : BackgroundService
{
#if DEBUG
    public const bool ReleaseBuild = false;
#else
    public const bool ReleaseBuild = true;
#endif

    /// <summary>A Release build; tests set it to run the check in their Debug build.</summary>
    public bool IsReleaseBuild { get; init; } = ReleaseBuild;

    public static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (UpdateCheck.OffReason(IsReleaseBuild, environment, config.Value.UpdateCheck) is { } reason)
        {
            logger.LogInformation("Update check is off: {Reason}", reason);
            return;
        }
        logger.LogInformation("Update check is on: once a day");
        try
        {
            await Task.Delay(FirstCheck, time, stoppingToken);
            using var timer = new PeriodicTimer(Interval, time);
            do
            {
                await check.Run(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
