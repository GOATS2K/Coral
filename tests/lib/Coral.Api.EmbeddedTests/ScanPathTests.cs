using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Coral.Database.Models;
using Coral.Dto.Auth;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>Only admins get a music folder's path from a scan, over the API and the library hub.</summary>
[Collection(nameof(Embedded))]
public class ScanPathTests
{
    private const string Folder = "/music/of/the/owner";

    private static readonly string[] Events = ["LibraryScanProgress", "LibraryScanComplete", "LibraryScanFailed"];

    [Fact]
    public async Task TheApi_GivesThePathToAdminsOnly()
    {
        await using var coral = await LibraryFixture.Start();
        var (admin, user) = await SignIn(coral);
        using var _ = admin.Api;
        using var __ = user.Api;
        var scan = await StartScan(coral);

        foreach (var path in new[] { "api/scan/active", $"api/scan/progress/{scan}" })
        {
            Assert.Equal(Folder, Name(Scan(await admin.Api.Get<JsonElement>(path), scan)));
            var forUser = Scan(await user.Api.Get<JsonElement>(path), scan);
            Assert.Equal("", Name(forUser));
            Assert.Equal(12, forUser.GetProperty("expectedTracks").GetInt32());
        }

        var startedByAdmin = (await admin.Api.Post<JsonElement>("api/scan", new { })).GetProperty("scans").EnumerateArray().ToList();
        var startedByUser = (await user.Api.Post<JsonElement>("api/scan", new { })).GetProperty("scans").EnumerateArray().ToList();
        Assert.Equal([TestFolders.Music], startedByAdmin.Select(Name));
        Assert.Equal([""], startedByUser.Select(Name));
    }

    [Fact]
    public async Task TheHub_GivesThePathToAdminsOnly()
    {
        await using var coral = await LibraryFixture.Start();
        var (admin, user) = await SignIn(coral);
        using var _ = admin.Api;
        using var __ = user.Api;
        await using var adminHub = await Listener.Connect(coral, admin.Login);
        await using var userHub = await Listener.Connect(coral, user.Login);
        await using var signedOutHub = await Listener.Connect(coral, null);
        Listener[] others = [userHub, signedOutHub];
        var reporter = coral.App.Services.GetRequiredService<IScanReporter>();

        var scan = await StartScan(coral);
        foreach (var method in new[] { "GetActiveScans", "GetProgress" })
        {
            Assert.Equal(Folder, Name(Scan(await adminHub.Hub.InvokeAsync<JsonElement>(method), scan)));
            foreach (var other in others)
            {
                var progress = Scan(await other.Hub.InvokeAsync<JsonElement>(method), scan);
                Assert.Equal("", Name(progress));
                Assert.Equal(12, progress.GetProperty("expectedTracks").GetInt32());
            }
        }
        await reporter.CompleteScan(scan);

        var failed = await StartScan(coral);
        await reporter.FailScan(failed, $"Could not find '{Folder}/a.flac'.");

        foreach (var (id, end) in new[] { (scan, "LibraryScanComplete"), (failed, "LibraryScanFailed") })
        {
            // Each client gets each event once
            Assert.Equal([new NamedEvent("LibraryScanProgress", Folder), new NamedEvent(end, Folder)], await adminHub.Until(id, end));
            foreach (var other in others)
                Assert.Equal([new NamedEvent("LibraryScanProgress", ""), new NamedEvent(end, "")], await other.Until(id, end));
        }
        Assert.Contains(Folder, adminHub.Text(failed));
        Assert.All(others, other => Assert.DoesNotContain(Folder, other.Text(failed)));
    }

    [Fact]
    public async Task ARoleChange_AppliesToAnOpenHubConnection()
    {
        await using var coral = await LibraryFixture.Start();
        var (admin, user) = await SignIn(coral);
        using var _ = admin.Api;
        using var __ = user.Api;
        await using var hub = await Listener.Connect(coral, user.Login);
        var reporter = coral.App.Services.GetRequiredService<IScanReporter>();

        foreach (var (role, name) in new[] { ("Admin", Folder), ("User", "") })
        {
            using var changed = await admin.Api.Http.PutAsJsonAsync($"api/users/{user.Login.User.Id}/role", new { role });
            changed.EnsureSuccessStatusCode();
            var scan = await StartScan(coral);
            await reporter.CompleteScan(scan);
            Assert.Equal([new NamedEvent("LibraryScanProgress", name), new NamedEvent("LibraryScanComplete", name)],
                await hub.Until(scan, "LibraryScanComplete"));
        }
    }

    private sealed record SignedIn(CoralApi Api, LoginResponse Login);

    private sealed record AdminAndUser(SignedIn Admin, SignedIn User);

    private static async Task<AdminAndUser> SignIn(EmbeddedCoral coral)
    {
        var admin = LibraryFixture.Api(coral);
        var adminLogin = await coral.SignInOwner(CoralApi.Desktop);
        admin.SignedInAs(adminLogin);
        var username = $"listener-{Guid.NewGuid():N}"[..20];
        await admin.Post("api/users", new { username, password = "moons-on-the-road", role = "User" });
        var user = LibraryFixture.Api(coral);
        var userLogin = await user.Post<LoginResponse>("api/auth/login",
            new LoginRequest(username, "moons-on-the-road", CoralApi.Desktop));
        user.SignedInAs(userLogin);
        return new AdminAndUser(new SignedIn(admin, adminLogin), new SignedIn(user, userLogin));
    }

    /// <summary>A scan the real reporter tracks, of a folder that isn't there: it stays until the test ends it.</summary>
    private static async Task<Guid> StartScan(EmbeddedCoral coral)
    {
        var reporter = coral.App.Services.GetRequiredService<IScanReporter>();
        var id = Guid.NewGuid();
        reporter.RegisterScan(id, 0, new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = Folder });
        await reporter.FilesCounted(id, 12);
        return id;
    }

    /// <summary>The scan in a list of scans, or the one scan itself.</summary>
    private static JsonElement Scan(JsonElement answer, Guid id) => answer.ValueKind == JsonValueKind.Array
        ? answer.EnumerateArray().Single(s => s.GetProperty("requestId").GetGuid() == id)
        : answer;

    private static string Name(JsonElement scan) => scan.GetProperty("libraryName").GetString()!;

    private sealed record NamedEvent(string Event, string LibraryName);

    private sealed record Event(string Name, JsonElement Scan);

    /// <summary>A library hub connection and the scan events it got.</summary>
    private sealed class Listener(HubConnection hub) : IAsyncDisposable
    {
        private readonly ConcurrentQueue<Event> _events = new();

        public HubConnection Hub => hub;

        public static async Task<Listener> Connect(EmbeddedCoral coral, LoginResponse? login)
        {
            var listener = new Listener(new HubConnectionBuilder()
                .WithUrl(new Uri(coral.BaseAddress, "hubs/library"), o =>
                {
                    o.Transports = HttpTransportType.LongPolling;
                    o.HttpMessageHandlerFactory = _ => coral.Handler;
                    if (login != null) o.AccessTokenProvider = () => Task.FromResult<string?>(login.AccessToken);
                })
                .Build());
            foreach (var name in Events)
                listener.Hub.On<JsonElement>(name, scan => listener._events.Enqueue(new Event(name, scan)));
            await listener.Hub.StartAsync();
            // Answered only after the server's OnConnectedAsync
            await listener.Hub.InvokeAsync<JsonElement>("GetProgress");
            return listener;
        }

        private IEnumerable<Event> Of(Guid scan) => _events.Where(e => e.Scan.GetProperty("requestId").GetGuid() == scan);

        public string Text(Guid scan) => string.Join("\n", Of(scan).Select(e => e.Scan.GetRawText()));

        /// <summary>The events of a scan with their libraryName, once its end event is here.</summary>
        public async Task<List<NamedEvent>> Until(Guid scan, string end)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (Of(scan).All(e => e.Name != end))
            {
                Assert.True(DateTime.UtcNow < deadline, $"No {end} in 10 s");
                await Task.Delay(20);
            }
            return Of(scan).Select(e => new NamedEvent(e.Name, Name(e.Scan))).ToList();
        }

        public ValueTask DisposeAsync() => hub.DisposeAsync();
    }
}
