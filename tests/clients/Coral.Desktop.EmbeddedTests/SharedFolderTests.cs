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
        var app = AppShell.Create();
        var shell = app.Shell;
        var server = await StandaloneServer.Start(TestFolders.Data);
        try
        {
            await shell.Start();
            Assert.True(shell.UsesThisComputer);
            // The standalone server keeps the folder; Desktop started no server of its own.
            Assert.False(shell.OnThisComputer);
            var running = Assert.IsType<RunningConnection>(app.Local.Current);
            Assert.Equal(server.Address, running.Address);
            Assert.Equal(DataFolderHolderKind.Standalone, DataFolderLock.ReadHolder(TestFolders.Data)?.Kind);
            Assert.Equal(server.Process.Id, DataFolderLock.ReadHolder(TestFolders.Data)?.Pid);

            var api = shell.Api!;
            Assert.Equal(first.Owner.Id, (await api.Me()).Id);
            Assert.Equal(first.Albums.Count, (await api.AllAlbums()).Count);

            // A first start with "Use this computer" signs in to it with local sign-in.
            var login = await app.Local.SignIn(null);
            Assert.Equal(first.Owner.Id, login.User.Id);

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
            // The same tokens work: both servers share the data folder's users and keys.
            Assert.Equal(first.Albums.Count, (await api.AllAlbums()).Count);
        }
        finally
        {
            await server.DisposeAsync();
            await app.Close();
        }
    }
}
