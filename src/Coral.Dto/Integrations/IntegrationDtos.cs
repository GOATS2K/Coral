namespace Coral.Dto.Integrations;

public record UserIntegrationDto
{
    public string IntegrationName { get; init; } = null!;
    public string DisplayName { get; init; } = null!;
    public string? ExternalUsername { get; init; }
}

public record AvailableIntegrationDto
{
    public string Name { get; init; } = null!;
    public string DisplayName { get; init; } = null!;
    public string Description { get; init; } = null!;
}

public record LastFmConfigRequest
{
    public string ApiKey { get; init; } = null!;
    public string SharedSecret { get; init; } = null!;
}

public record LastFmConfigResponse
{
    public string? Username { get; init; }
    public bool IsConnected { get; init; }
    public bool HasCredentials { get; init; }
}
