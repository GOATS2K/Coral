namespace Coral.Database.Models;

public class UserIntegration : BaseTable
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public string IntegrationName { get; set; } = null!;
    public string Config { get; set; } = "{}";
    public string ConfigType { get; set; } = null!;
}
