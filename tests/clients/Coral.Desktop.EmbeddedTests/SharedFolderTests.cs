using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// "Use this computer" while a real standalone Coral server (a child process on a free port) has the same data folder:
/// Desktop uses that server with local sign-in and starts none of its own. When it stops, Desktop starts its own.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class SharedFolderTests(FirstStart first)
{
    [Fact]
    public async Task UsesTheRunningServerThenTakesOverWhenItStops()
    {
        var sent = new System.Collections.Concurrent.ConcurrentQueue<(LocalConnection Connection, string? Token)>();
        var app = AppShell.Create((connection, token) => sent.Enqueue((connection, token)));
        var shell = app.Shell;
        var server = await StandaloneServer.Start(TestFolders.Data);
        try
        {
            await shell.Start();
            Assert.True(shell.UsesThisComputer);
            // The standalone server keeps the folder; Desktop started no server of its own.
            Assert.False(shell.OnThisComputer);
            // For the GPU files that server restarts by itself, not this app.
            Assert.False(((IServerRestartHost)shell).ServerIsInThisApp);
            var running = Assert.IsType<RunningConnection>(app.Local.Current);
            Assert.Equal(server.Address, running.Address);
            Assert.Equal(DataFolderHolderKind.Standalone, DataFolderLock.ReadHolder(TestFolders.Data)?.Kind);
            Assert.Equal(server.Process.Id, DataFolderLock.ReadHolder(TestFolders.Data)?.Pid);

            var api = shell.Api!;
            Assert.Equal(first.Owner.Id, (await api.Me()).Id);
            Assert.Equal(first.Albums.Count, (await api.AllAlbums()).Count);

            // A first start with "Use this computer" signs in to it with local sign-in.
            var login = await app.Local.SignIn();
            Assert.Equal(first.Owner.Id, login.User.Id);

            // A track streams from the running server's own address: mpv opens the link itself, without the app's handler.
            var album = await api.Album(first.Albums[0].Id);
            shell.Play(album.Tracks, 0, null);
            await AppShell.Until(() => app.Engine.Opened.Count > 0, "the player to open a track");
            var opened = app.Engine.Opened[0];
            Assert.Equal(server.Address.Authority, opened.Authority);
            using (var http = new HttpClient())
            using (var stream = await http.GetAsync(opened, HttpCompletionOption.ResponseHeadersRead))
                Assert.True(stream.IsSuccessStatusCode, $"{opened}: {stream.StatusCode}");

            // It stops: the can't-reach state, then Desktop starts its built-in server on the free folder.
            await server.Kill();
            var e = await Assert.ThrowsAsync<CoralApiException>(() => api.Me());
            Assert.True(e.Unreachable);
            shell.Failed(e);
            Assert.True(shell.Offline);
            await shell.RetryOfflineCommand.ExecuteAsync(null);
            Assert.False(shell.Offline);
            Assert.True(shell.OnThisComputer);
            Assert.IsType<EmbeddedConnection>(app.Local.Current);
            Assert.Equal(first.Albums.Count, (await api.AllAlbums()).Count);

            // Now a track plays from its own file.
            app.Engine.Opened.Clear();
            shell.Play(album.Tracks, 0, null);
            await AppShell.Until(() => app.Engine.Opened.Count > 0, "the player to open a track");
            Assert.True(app.Engine.Opened[0].IsFile, app.Engine.Opened[0].ToString());

            // The built-in server got a sign-in of its own: no token sent to the running server ever reached it.
            var toRunning = sent.Where(s => s.Connection is RunningConnection).Select(s => s.Token).ToHashSet();
            var toBuiltIn = sent.Where(s => s.Connection is EmbeddedConnection).Select(s => s.Token).ToHashSet();
            Assert.NotEmpty(toRunning);
            Assert.NotEmpty(toBuiltIn);
            Assert.Empty(toRunning.Intersect(toBuiltIn));
            Assert.Equal((await app.Local.SignIn()).AccessToken, Assert.Single(toBuiltIn));
        }
        finally
        {
            await server.DisposeAsync();
            await app.Close();
        }
    }
}
