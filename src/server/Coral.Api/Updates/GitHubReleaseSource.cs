using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Coral.Configuration;

namespace Coral.Api.Updates;

/// <summary>
/// The newest release of GOATS2K/Coral from GitHub's public releases API (no token). /releases/latest skips drafts and
/// pre-releases, and answers 404 while the repo has no release.
/// </summary>
public sealed class GitHubReleaseSource : IReleaseSource
{
    public static readonly Uri Latest = new("https://api.github.com/repos/GOATS2K/Coral/releases/latest");

    public const string ClientName = "github-releases";

    private readonly IHttpClientFactory _clients;

    public GitHubReleaseSource(IHttpClientFactory clients) => _clients = clients;

    /// <summary>The named client's settings: GitHub's API refuses requests without a User-Agent.</summary>
    public static void Configure(HttpClient http, BuildInfo build)
    {
        http.Timeout = TimeSpan.FromSeconds(30);
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Coral", build.Version));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<string?> LatestVersion(CancellationToken cancellationToken)
    {
        using var response = await _clients.CreateClient(ClientName).GetAsync(Latest, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        return json.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String
            ? tag.GetString()
            : throw new InvalidDataException("GitHub's latest release has no tag_name.");
    }
}
