using System.Net.Http.Json;
using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

/// <summary>
/// The kiruna <c>coral</c> scratch server with real music (.kiruna/README.md), for view tests that draw real data:
/// <c>await ViewShell.Create(await RealServer.SignIn(), name: "...")</c>. Opt-in: set KIRUNA_SERVICE_CORAL_URL (a
/// desktop box has it). Without it <see cref="Url"/> is null and a test returns at once.
/// </summary>
internal static class RealServer
{
    public static Uri? Url => CoralApi.Normalize(Environment.GetEnvironmentVariable("KIRUNA_SERVICE_CORAL_URL"));

    private sealed record LocalDevice(string Name, string Type, string Os);
    private sealed record LocalLogin(LocalDevice Device);

    /// <summary>Signs in without a password (POST /api/auth/local, the server's owner) as a native device.</summary>
    public static async Task<CoralApi> SignIn()
    {
        var url = Url ?? throw new InvalidOperationException("KIRUNA_SERVICE_CORAL_URL isn't set");
        using var http = new HttpClient { BaseAddress = url, Timeout = TimeSpan.FromSeconds(30) };
        using var response = await http.PostAsJsonAsync("api/auth/local",
            new LocalLogin(new LocalDevice("Coral.Desktop.Tests", "Native", "Linux")), CoralApi.Json);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"POST {url}api/auth/local: {(int)response.StatusCode} {body}");
        var login = System.Text.Json.JsonSerializer.Deserialize<LoginResponse>(body, CoralApi.Json)!;
        return new CoralApi(url, new Tokens(login.AccessToken!, login.RefreshToken), _ => { }, () => { });
    }
}
