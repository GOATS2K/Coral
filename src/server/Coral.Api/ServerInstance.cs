namespace Coral.Api;

/// <summary>This server run's random id (the data folder lock's), answered by GET /api/auth/status.</summary>
public record ServerInstance(string Id);
