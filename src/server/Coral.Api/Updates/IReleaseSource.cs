namespace Coral.Api.Updates;

/// <summary>Where the update check reads the newest Coral release. Today GitHub; later maybe a proxy (Constellation).</summary>
public interface IReleaseSource
{
    /// <summary>The newest release's tag ("v1.1.0"), or null when there is none. Throws when it can't be read.</summary>
    Task<string?> LatestVersion(CancellationToken cancellationToken);
}
