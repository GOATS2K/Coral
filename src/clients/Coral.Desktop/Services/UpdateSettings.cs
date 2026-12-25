using System.Text.Json;
using Coral.Configuration;

namespace Coral.Desktop.Services;

/// <summary>
/// The daily update check follows Coral's config.json on this computer (the file the built-in server uses):
/// <c>"UpdateCheck": { "Enabled": false }</c>, or <c>CORAL_UpdateCheck__Enabled=false</c>, turns it off. The button
/// still works.
/// </summary>
public static class UpdateSettings
{
    public const string Variable = "CORAL_UpdateCheck__Enabled";

    public static bool DailyCheck() => DailyCheck(Environment.GetEnvironmentVariable(Variable), ReadConfig());

    internal static bool DailyCheck(string? variable, string? configJson)
    {
        if (bool.TryParse(variable, out var fromVariable)) return fromVariable;
        if (configJson is null) return true;
        try
        {
            using var json = JsonDocument.Parse(configJson);
            return !(json.RootElement.TryGetProperty("UpdateCheck", out var check)
                     && check.ValueKind == JsonValueKind.Object
                     && check.TryGetProperty("Enabled", out var enabled)
                     && enabled.ValueKind == JsonValueKind.False);
        }
        catch (JsonException e)
        {
            Console.Error.WriteLine($"[Coral] updates: couldn't read the server's settings: {e.Message}");
            return true;
        }
    }

    private static string? ReadConfig()
    {
        try
        {
            var file = ApplicationConfiguration.ConfigurationFile;
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] updates: couldn't open the server's settings: {e.Message}");
            return null;
        }
    }
}
