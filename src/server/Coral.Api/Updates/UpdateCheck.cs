using Coral.Configuration;
using Coral.Configuration.Models;

namespace Coral.Api.Updates;

/// <summary>
/// The newest Coral release (GET /api/version's latest). Only <see cref="Workers.UpdateCheckWorker"/> runs
/// <see cref="Run"/>; the value is one string swapped in one step, so readers need no lock.
/// </summary>
public sealed class UpdateCheck(IReleaseSource source, ILogger<UpdateCheck> logger)
{
    private string? _latest;

    /// <summary>The newest release version ("1.1.0"), or null when unknown, when the check is off or after a failed check.</summary>
    public string? Latest => Volatile.Read(ref _latest);

    /// <summary>Reads the newest release once. A failure is logged and sets <see cref="Latest"/> to null; it never throws.</summary>
    public async Task Run(CancellationToken cancellationToken)
    {
        string? latest = null;
        try
        {
            var tag = await source.LatestVersion(cancellationToken);
            if (tag is null)
                logger.LogInformation("Update check: no Coral release yet");
            else if (CoralVersion.TryParse(tag, out var version))
            {
                latest = version.ToString();
                logger.LogInformation("Update check: the newest Coral release is {Latest}", latest);
            }
            else
                logger.LogWarning("Update check: the newest release's tag {Tag} is not a version", tag);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Update check failed: {Message}", e.Message);
        }
        Volatile.Write(ref _latest, latest);
    }

    /// <summary>
    /// Why the check is off, or null when it runs: only a Release build outside the Development environment with
    /// UpdateCheck.Enabled checks, so scratch servers, test runs and debug builds never call GitHub.
    /// </summary>
    public static string? OffReason(bool releaseBuild, IHostEnvironment environment, UpdateCheckSettings settings) =>
        !releaseBuild ? "a Debug build"
        : environment.IsDevelopment() ? "the Development environment"
        : !settings.Enabled ? "UpdateCheck.Enabled is false"
        : null;
}
