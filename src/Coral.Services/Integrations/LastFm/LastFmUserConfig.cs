namespace Coral.Services.Integrations.LastFm;

public class LastFmUserConfig
{
    public string ApiKey { get; set; } = null!;
    public string SharedSecret { get; set; } = null!;
    public string? SessionKey { get; set; }
    public string? Username { get; set; }
}
