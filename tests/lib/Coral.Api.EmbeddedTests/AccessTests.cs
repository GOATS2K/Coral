using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Coral.Configuration;
using Coral.Dto.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>An endpoint that answers without a sign-in, and why.</summary>
public record OpenEndpoint(string Method, string Route, string Reason);

/// <summary>Who may call what, on the real request pipeline of the built-in server.</summary>
[Collection(nameof(Embedded))]
public class AccessTests
{
    /// <summary>
    /// Every endpoint that answers without a sign-in. A new endpoint is open only when it is added here with its reason.
    /// </summary>
    public static readonly OpenEndpoint[] Open =
    [
        new("GET", "api/Auth/status", "Sign-in: whether the server needs setup and has local sign-in."),
        new("POST", "api/Auth/local", "Sign-in: without a password, from this machine or the local network."),
        new("POST", "api/Auth/login", "Sign-in."),
        new("POST", "api/Auth/refresh", "Sign-in: a new access token from a refresh token."),
        new("POST", "api/Auth/register", "Setup: the first user. Later it answers 403, checked in the action."),
        new("*", "/api/health", "Health."),
        new("GET", "api/Artwork", "Covers: apps load them in image views with no token."),
        new("GET", "api/Artwork/{artworkId}", "Covers: apps load them in image views with no token."),
        new("GET", "api/stream/tracks/{trackId}/file", "A signed URL, checked in the action. Without one it answers 401."),
        new("HEAD", "api/stream/tracks/{trackId}/file", "A signed URL, checked in the action. Without one it answers 401."),
        new("GET", "api/stream/hls/{jobId}/{fileName}", "A stream's HLS files, found by its random job id."),
        new("HEAD", "api/stream/hls/{jobId}/{fileName}", "A stream's HLS files, found by its random job id."),
        new("GET", "api/shared/{token}", "A shared album: its link is checked on every request (SharedLinkFilter)."),
        new("GET", "api/shared/{token}/cover", "A shared album: its link is checked on every request (SharedLinkFilter)."),
        new("GET", "api/shared/{token}/tracks/{key:guid}/stream", "A shared album: its link is checked on every request (SharedLinkFilter)."),
        new("GET", "api/shared/{token}/hls/{stream:guid}/{fileName}", "A shared album: its link is checked on every request (SharedLinkFilter)."),
        new("GET", "api/shared/{token}/tracks/{key:guid}/file", "A shared album: its link is checked on every request (SharedLinkFilter)."),
        new("GET", "api/shared/{token}/file", "A shared album: its link is checked on every request (SharedLinkFilter)."),
        new("GET", "/share/{token}/{page?}", "A shared album's page: the web client's index.html with a preview card."),
        new("HEAD", "/share/{token}/{page?}", "A shared album's page: the web client's index.html with a preview card."),
        new("*", "/api/{**path}", "Unknown API routes: an ApiError 404."),
        new("GET", "{*path:nonfile}", "The web client's index.html."),
        new("HEAD", "{*path:nonfile}", "The web client's index.html."),
    ];

    [Fact]
    public async Task OnlyTheListedEndpoints_AnswerWithoutASignIn()
    {
        await using var coral = await LibraryFixture.Start();

        var open = ((IEndpointRouteBuilder)coral.App).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null
                               || endpoint.Metadata.GetMetadata<IAuthorizeData>() == null)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => $"{method} {endpoint.RoutePattern.RawText}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(Open.Select(e => $"{e.Method} {e.Route}").Order(StringComparer.Ordinal).SequenceEqual(open),
            "Open endpoints differ from the list. Add a new one to Open with its reason, or give it [Authorize]. Open now:\n"
            + string.Join("\n", open));
    }

    /// <summary>On Windows a backslash or a drive in the name once led to files outside the stream's folder.</summary>
    [Fact]
    public async Task HlsFiles_ComeOnlyFromTheStreamsFolder()
    {
        await using var coral = await LibraryFixture.Start();
        using var http = new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress };
        var outside = Path.Combine(ApplicationConfiguration.HLSDirectory, "outside.mp4");
        Directory.CreateDirectory(ApplicationConfiguration.HLSDirectory);
        await File.WriteAllTextAsync(outside, "not a stream");
        try
        {
            foreach (var name in new[] { @"..\outside.mp4", outside })
            {
                using var response = await http.GetAsync($"api/stream/hls/{Guid.NewGuid()}/{Uri.EscapeDataString(name)}");
                Assert.False(response.IsSuccessStatusCode, $"{name} answered {(int)response.StatusCode}");
            }
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Theory]
    [InlineData("api/plugin/load")]
    [InlineData("api/plugin/unload")]
    public async Task Plugins_NeedAnAdmin(string path)
    {
        await using var coral = await LibraryFixture.Start();
        using var http = new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress };

        using (var signedOut = await http.PostAsync(path, null))
            Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);

        var admin = await coral.SignInOwner(CoralApi.Desktop);
        var user = await AddUser(http, admin);

        using (var asUser = await Send(http, HttpMethod.Post, path, user))
            Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);

        using (var asAdmin = await Send(http, HttpMethod.Post, path, admin))
            Assert.Equal(HttpStatusCode.OK, asAdmin.StatusCode);

        // A GET changes nothing: a web page can't make the browser load or unload plugins
        using (var get = await Send(http, HttpMethod.Get, path, admin))
            Assert.False(get.IsSuccessStatusCode, $"GET {path} answered {(int)get.StatusCode}");
    }

    [Fact]
    public async Task Register_IsOnlyForTheFirstUser()
    {
        await using var coral = await LibraryFixture.Start();
        using var http = new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress };
        var admin = await coral.SignInOwner(CoralApi.Desktop);
        var user = await AddUser(http, admin);

        foreach (var login in new[] { null, user, admin })
        {
            var username = $"extra-{Guid.NewGuid():N}"[..20];
            using var register = new HttpRequestMessage(HttpMethod.Post, "api/auth/register")
            {
                Content = JsonContent.Create(new RegisterRequest(username, "moons-on-the-road", CoralApi.Desktop), options: CoralApi.Json),
            };
            if (login != null) register.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            using var response = await http.SendAsync(register);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

            using var users = await Send(http, HttpMethod.Get, "api/users", admin);
            Assert.DoesNotContain(username, await users.Content.ReadAsStringAsync());
        }
    }

    [Theory]
    [InlineData("GET", "api/Onboarding/root-directories")]
    [InlineData("GET", "api/Onboarding/list-directories?path=/")]
    [InlineData("GET", "api/Onboarding/music-libraries")]
    [InlineData("POST", "api/Onboarding/register?path=/nowhere-at-all")]
    [InlineData("GET", "api/shared-links")]
    [InlineData("POST", "api/shared-links")]
    [InlineData("PUT", "api/shared-links/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11")]
    [InlineData("DELETE", "api/shared-links/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11")]
    [InlineData("POST", "api/shared-links/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11/restore")]
    [InlineData("POST", "api/Onboarding/configure-inference")]
    [InlineData("GET", "api/music-folders")]
    [InlineData("POST", "api/music-folders")]
    [InlineData("POST", "api/music-folders/batch")]
    [InlineData("PATCH", "api/music-folders/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11")]
    [InlineData("GET", "api/music-folders/count?path=/nowhere-at-all")]
    [InlineData("GET", "api/music-folders/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11/album-counts")]
    public async Task FoldersAnalysisAndSharedLinks_NeedAnAdmin(string method, string path)
    {
        await using var coral = await LibraryFixture.Start();
        using var http = new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress };
        var admin = await coral.SignInOwner(CoralApi.Desktop);
        var user = await AddUser(http, admin);

        using (var signedOut = await http.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)))
            Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        using (var asUser = await Send(http, new HttpMethod(method), path, user))
            Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);
        // An admin gets in: the answer is the action's own
        using (var asAdmin = await Send(http, new HttpMethod(method), path, admin))
            Assert.NotEqual(HttpStatusCode.Forbidden, asAdmin.StatusCode);
    }

    [Theory]
    [InlineData("POST", "api/music-folders", """{ "path": "/", "albumsWithoutName": 7 }""")]
    [InlineData("POST", "api/music-folders/batch", """{ "folders": [{ "path": "/", "albumsWithoutName": 7 }] }""")]
    [InlineData("POST", "api/music-folders/batch", """{ "folders": [null] }""")]
    [InlineData("POST", "api/music-folders/batch", """{ "folders": [{ "path": "" }] }""")]
    [InlineData("PATCH", "api/music-folders/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11", """{ "albumsWithoutName": 7 }""")]
    [InlineData("PATCH", "api/music-folders/2f0a1a52-6d0f-4a7e-9b52-0f0f5b8f3c11", """{ "albumsWithoutName": "Other" }""")]
    public async Task ABadRequest_Answers400(string method, string path, string body)
    {
        await using var coral = await LibraryFixture.Start();
        using var http = new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress };
        var admin = await coral.SignInOwner(CoralApi.Desktop);
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin.AccessToken);

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<LoginResponse> AddUser(HttpClient http, LoginResponse admin)
    {
        var username = $"listener-{Guid.NewGuid():N}"[..20];
        using var create = new HttpRequestMessage(HttpMethod.Post, "api/users")
        {
            Content = JsonContent.Create(new { username, password = "moons-on-the-road", role = "User" }),
        };
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin.AccessToken);
        using (var created = await http.SendAsync(create))
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var login = await http.PostAsJsonAsync("api/auth/login",
            new LoginRequest(username, "moons-on-the-road", CoralApi.Desktop), CoralApi.Json);
        login.EnsureSuccessStatusCode();
        return (await login.Content.ReadFromJsonAsync<LoginResponse>(CoralApi.Json))!;
    }

    private static Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string path, LoginResponse login)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return http.SendAsync(request);
    }
}
