namespace Coral.Services;

/// <summary>The username Coral Desktop's built-in server gives the owner it makes on first start.</summary>
public static class OwnerName
{
    public const string Fallback = "admin";

    /// <summary>
    /// The OS user name when the username rule accepts it as it is; otherwise "admin". Nothing is removed from it:
    /// "John Smith" gives "admin", never "JohnSmith".
    /// </summary>
    public static string From(string? osUserName) =>
        osUserName is { Length: > 0 } && RegexPatterns.Username().IsMatch(osUserName) ? osUserName : Fallback;
}
