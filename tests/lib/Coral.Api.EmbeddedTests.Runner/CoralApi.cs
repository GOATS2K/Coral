using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Coral.Dto.Auth;
using Coral.Services;
using Microsoft.Extensions.DependencyInjection;
using OS = Coral.Database.Models.OperatingSystem;

namespace Coral.Api.EmbeddedTests;

/// <summary>What a folder holds, as the API answers it: the same on the built-in and the standalone server.</summary>
public record LibrarySnapshot(
    Guid OwnerId,
    string OwnerName,
    bool OwnerHasPassword,
    List<Guid> Albums,
    List<PlaylistSnapshot> Playlists,
    List<Guid> RecentlyPlayed);

public record PlaylistSnapshot(Guid Id, string Name, List<Guid> Tracks);

/// <summary>The calls the tests make, over an HttpClient to either server.</summary>
public sealed class CoralApi(HttpClient http) : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static readonly DeviceInfo Desktop = new("Coral Desktop tests", Coral.Database.Models.DeviceType.Native, OS.Linux);

    public HttpClient Http { get; } = http;

    public void SignedInAs(LoginResponse login) =>
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

    public async Task<T> Get<T>(string path)
    {
        using var response = await Http.GetAsync(path);
        await EnsureSuccess(response, path);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task<T> Post<T>(string path, object body)
    {
        using var response = await Http.PostAsJsonAsync(path, body, Json);
        await EnsureSuccess(response, path);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public async Task Post(string path, object body)
    {
        using var response = await Http.PostAsJsonAsync(path, body, Json);
        await EnsureSuccess(response, path);
    }

    private static async Task EnsureSuccess(HttpResponseMessage response, string path)
    {
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}", null, response.StatusCode);
    }

    public Task<LoginResponse> LocalSignIn() => Post<LoginResponse>("api/auth/local", new LocalLoginRequest(Desktop));

    public Task<AuthStatusResponse> Status() => Get<AuthStatusResponse>("api/auth/status");

    public Task<UserDto> Me() => Get<UserDto>("api/auth/me");

    public async Task<List<Guid>> AlbumIds() =>
        (await Get<List<JsonElement>>("api/albums/all")).Select(a => a.GetProperty("id").GetGuid()).Order().ToList();

    /// <summary>
    /// Adds a music folder and waits until its scan has indexed every track. A scan stays active until its tracks are
    /// analysed, which never happens here (<see cref="NoModelDownload"/>).
    /// </summary>
    public async Task AddMusicFolderAndScan(string path)
    {
        await Post<JsonElement>("api/music-folders", new { path });
        var deadline = DateTime.UtcNow.AddMinutes(2);
        var lastAlbums = -1;
        while (true)
        {
            // The count of tracks added runs ahead of what is saved: wait for the albums to stop changing too
            var scans = await Get<List<JsonElement>>("api/scan/active");
            var albums = (await AlbumIds()).Count;
            if (scans.Count > 0 && scans.All(Indexed) && albums > 0 && albums == lastAlbums)
                return;
            lastAlbums = albums;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The scan of {path} didn't index its tracks in 2 minutes: {JsonSerializer.Serialize(scans)}");
            await Task.Delay(500);
        }
    }

    private static bool Indexed(JsonElement scan) =>
        scan.GetProperty("tracksAdded").GetInt32() + scan.GetProperty("tracksUpdated").GetInt32()
        + scan.GetProperty("tracksSkipped").GetInt32() >= scan.GetProperty("expectedTracks").GetInt32();

    /// <summary>A playlist with the first two tracks of the first album, and a play of the first one.</summary>
    public async Task AddPlaylistAndPlay()
    {
        var album = (await AlbumIds()).First();
        var tracks = (await Get<List<JsonElement>>($"api/albums/{album}/tracks"))
            .Select(t => t.GetProperty("id").GetGuid()).Take(2).ToList();
        await Post<JsonElement>("api/playlists", new { name = "Moons on the road", trackIds = tracks });
        await Post("api/history/plays", new { id = Guid.NewGuid(), trackId = tracks[0] });
    }

    public async Task<LibrarySnapshot> Snapshot()
    {
        var me = await Me();
        var playlists = new List<PlaylistSnapshot>();
        foreach (var summary in await Get<List<JsonElement>>("api/playlists"))
        {
            var playlist = await Get<JsonElement>($"api/playlists/{summary.GetProperty("id").GetGuid()}");
            playlists.Add(new PlaylistSnapshot(
                playlist.GetProperty("id").GetGuid(),
                playlist.GetProperty("name").GetString()!,
                playlist.GetProperty("tracks").EnumerateArray()
                    .Select(t => t.GetProperty("track").GetProperty("id").GetGuid()).ToList()));
        }

        var recent = (await Get<List<JsonElement>>("api/history/recent"))
            .Select(r => r.GetProperty("id").GetGuid()).ToList();
        return new LibrarySnapshot(me.Id, me.Username, me.HasPassword, await AlbumIds(), playlists, recent);
    }

    public void Dispose() => Http.Dispose();
}

/// <summary>
/// The embedding worker downloads its model when it starts. The tests don't need it: wait until stopped, so CI
/// downloads nothing.
/// </summary>
public sealed class NoModelDownload : IEmbeddingModelDownloader
{
    public static void Use(IServiceCollection services) =>
        services.AddSingleton<IEmbeddingModelDownloader, NoModelDownload>();

    public Task EnsureModelExists(CancellationToken cancellationToken = default) =>
        Task.Delay(Timeout.Infinite, cancellationToken);
}
