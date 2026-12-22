using System.ComponentModel.DataAnnotations.Schema;

namespace Coral.Database.Models;

public enum UserRole
{
    User = 0,
    Admin = 1
}

public class User : BaseTable
{
    public string Username { get; set; } = null!;
    /// <summary>Empty for an owner made by Coral Desktop's built-in server, who has no password yet.</summary>
    public string PasswordHash { get; set; } = null!;

    [NotMapped]
    public bool HasPassword => !string.IsNullOrEmpty(PasswordHash);
    public UserRole Role { get; set; } = UserRole.User;

    public List<Device> Devices { get; set; } = new();
    public List<UserIntegration> Integrations { get; set; } = new();
}
