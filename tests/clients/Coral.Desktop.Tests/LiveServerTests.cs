using Coral.Desktop.Api;

namespace Coral.Desktop.Tests;

/// <summary>
/// Checks the app's models against a running server. Opt-in, like the snapshots: set CORAL_SNAPSHOT_SERVER,
/// CORAL_SNAPSHOT_USER and CORAL_SNAPSHOT_PASSWORD. Without them each test returns at once.
/// </summary>
public class LiveServerTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_SERVER");

    private static async Task<CoralApi> SignIn()
    {
        var uri = new Uri(Server!);
        var login = await CoralApi.Login(uri, Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_USER")!,
            Environment.GetEnvironmentVariable("CORAL_SNAPSHOT_PASSWORD")!, deviceId: null);
        return new CoralApi(uri, new Tokens(login.AccessToken!, login.RefreshToken), _ => { }, () => { });
    }

    /// <summary>A server with sortIndex (b3c97a9+) sends it on every album track, and AlbumOrder keeps the server's order.</summary>
    [Fact]
    public async Task AlbumsDecodeWithTheServersSortIndex()
    {
        if (Server is null) return;
        var api = await SignIn();
        var albums = (await api.Albums(limit: 25, offset: 0)).Data;
        Assert.NotEmpty(albums);
        foreach (var summary in albums)
        {
            var album = await api.Album(summary.Id);
            Assert.All(album.Tracks, t => Assert.NotNull(t.SortIndex));
            Assert.Equal(album.Tracks.Select(t => t.Id), album.Tracks.AlbumOrder().Select(t => t.Id));
        }
    }
}
