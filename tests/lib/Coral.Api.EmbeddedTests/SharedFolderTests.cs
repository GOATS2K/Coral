using System.Net;
using System.Net.Http.Json;
using Coral.Configuration;
using Coral.Dto.Auth;
using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>
/// The built-in and the standalone server share one data folder, one process at a time: a folder made by one opens in
/// the other with everything in it, Desktop finds a standalone server that has the folder, and a crash leaves
/// nothing blocked. The standalone server and the second built-in server run as child processes.
/// </summary>
[Collection(nameof(Embedded))]
public class SharedFolderTests(LibraryFixture fixture)
{
    [Fact]
    public async Task FolderOfTheBuiltInServer_OpensInTheStandaloneServer()
    {
        await using var server = await StandaloneServer.Start(TestFolders.Data);
        using var api = server.Api();

        var login = await api.LocalSignIn();
        api.SignedInAs(login);

        Assert.Equal(fixture.Library.OwnerId, login.User.Id);
        Assert.False(login.User.HasPassword);
        Assert.Equivalent(fixture.Library, await api.Snapshot(), strict: true);
        await server.Stop();
        // Stop() is a clean stop (SIGTERM) only where it can send one; on Windows it is a kill
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(0, server.Process.ExitCode);
            Assert.False(File.Exists(Path.Combine(TestFolders.Data, DataFolderLock.ServerFileName)));
        }
    }

    /// <summary>
    /// Task 438: a library a newer Coral (an updated Desktop) migrated stops an older standalone server before it
    /// opens the database, with a line that says what to do.
    /// </summary>
    [Fact]
    public async Task FolderMigratedByANewerCoral_StopsTheStandaloneServer()
    {
        var folder = TestFolders.New("newer");
        await using (var server = await StandaloneServer.Start(folder))
            await server.Stop();
        var database = Directory.GetFiles(folder, "coral.db", SearchOption.AllDirectories).Single();
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('29991231000000_FromANewerCoral', '11.0.1')";
            await insert.ExecuteNonQueryAsync();
        }

        await using var older = StandaloneServer.Launch(folder);
        Assert.Equal(1, await older.Exited(TimeSpan.FromMinutes(1)));
        Assert.Contains(DatabaseTooNewException.Line, older.Output);
        Assert.Null(DataFolderLock.ReadHolder(folder));
    }

    [Fact]
    public async Task FolderOfTheStandaloneServer_OpensInTheBuiltInServer_AsItsOwner()
    {
        var folder = TestFolders.New("standalone");
        LibrarySnapshot made;
        await using (var server = await StandaloneServer.Start(folder))
        {
            using var api = server.Api();
            api.SignedInAs(await api.Post<LoginResponse>("api/auth/register",
                new RegisterRequest("owner", "secret123", CoralApi.Desktop)));
            await api.AddMusicFolderAndScan(TestFolders.Music);
            await api.AddPlaylistAndPlay();
            made = await api.Snapshot();
            await server.Stop();
        }

        var opened = await Runner.Snapshot(folder);

        Assert.Equal("owner", opened.OwnerName);
        Assert.True(opened.OwnerHasPassword);
        Assert.Equivalent(made, opened, strict: true);
    }

    [Fact]
    public async Task FolderInUseByTheStandaloneServer_GivesItsAddress_AndLocalSignInWorksThere()
    {
        await using var server = await StandaloneServer.Start(TestFolders.Data);
        var config = File.GetLastWriteTimeUtc(ApplicationConfiguration.ConfigurationFile);

        var inUse = await Assert.ThrowsAsync<DataFolderInUseException>(LibraryFixture.Start);

        Assert.Equal(DataFolderHolderKind.Standalone, inUse.Holder!.Kind);
        Assert.Equal(server.Process.Id, inUse.Holder.Pid);
        Assert.Equal(server.Address.GetLeftPart(UriPartial.Authority), inUse.Holder.Addresses[0]);
        var running = await CoralHost.FindRunningServer(inUse);
        Assert.NotNull(running);
        Assert.Equal(server.Address, running.BaseAddress);
        Assert.True(running.LocalSignInAvailable);

        using var api = new CoralApi(new HttpClient { BaseAddress = running.BaseAddress });
        var login = await api.LocalSignIn();
        api.SignedInAs(login);
        Assert.Equal(fixture.Library.OwnerId, login.User.Id);
        Assert.Equal(fixture.Library.Albums, await api.AlbumIds());
        Assert.Equal(config, File.GetLastWriteTimeUtc(ApplicationConfiguration.ConfigurationFile));
        await server.Stop();
    }

    [Fact]
    public async Task AnotherServerAtTheAddress_IsNotUsed()
    {
        await using var server = await StandaloneServer.Start(TestFolders.Data);
        // A folder whose server file names the address of the server above, with another instance id: what an old
        // file would say after its server crashed and another took the port
        var other = TestFolders.New("other");
        using var held = DataFolderLock.Acquire(other);
        held.WriteServerFile(DataFolderHolderKind.Standalone, [server.Address.ToString()]);

        var inUse = Assert.Throws<DataFolderInUseException>(() => DataFolderLock.Acquire(other));

        Assert.Equal([server.Address.GetLeftPart(UriPartial.Authority)], inUse.Holder!.Addresses);
        Assert.Null(await CoralHost.FindRunningServer(inUse));
        await server.Stop();
    }

    [Fact]
    public async Task AfterACrash_TheFolderIsFree_AndTheOldAddressIsNotUsed()
    {
        await using (var server = await StandaloneServer.Start(TestFolders.Data))
        {
            await server.Kill();
            // Left by the crash
            Assert.Equal(server.Process.Id, DataFolderLock.ReadHolder(TestFolders.Data)!.Pid);
        }

        await using (var coral = await LibraryFixture.Start())
        {
            var holder = DataFolderLock.ReadHolder(TestFolders.Data)!;
            Assert.Equal(DataFolderHolderKind.Embedded, holder.Kind);
            Assert.Equal(Environment.ProcessId, holder.Pid);
            Assert.Empty(holder.Addresses);
        }

        await using (var again = await StandaloneServer.Start(TestFolders.Data))
        {
            await again.Stop();
        }
    }

    [Fact]
    public async Task StandaloneServer_WhileCoralDesktopRuns_StopsWithAClearLine()
    {
        var database = Path.Combine(TestFolders.Data, "coral.db");
        await using var coral = await LibraryFixture.Start();
        var before = TestFolders.Files(TestFolders.Data);

        await using var server = StandaloneServer.Launch(TestFolders.Data);

        Assert.Equal(1, await server.Exited(TimeSpan.FromMinutes(1)));
        Assert.Contains(
            $"Coral Desktop is using the data folder {Path.GetFullPath(TestFolders.Data)}. Close Coral Desktop and start again.",
            server.Lines);
        Assert.Equal(before, TestFolders.Files(TestFolders.Data));
        Assert.True(File.Exists(database));
    }

    [Fact]
    public async Task StandaloneServer_WhileAnotherRuns_StopsWithAClearLine()
    {
        var folder = TestFolders.New("two-servers");
        await using var first = await StandaloneServer.Start(folder);

        await using var second = StandaloneServer.Launch(folder);

        Assert.Equal(1, await second.Exited(TimeSpan.FromMinutes(1)));
        Assert.Contains(
            $"Another Coral server is using the data folder {Path.GetFullPath(folder)}. Stop it and start again.",
            second.Lines);
        await first.Stop();
    }

    [Fact]
    public async Task FirstPassword_ThroughTheApi_WorksOnce_ThenNeedsTheCurrentOne()
    {
        // A copy, so the owner of the shared folder keeps no password for the other tests
        var folder = TestFolders.CopyOf(TestFolders.Data);
        await using var server = await StandaloneServer.Start(folder);
        using var api = server.Api();
        var login = await api.LocalSignIn();
        api.SignedInAs(login);
        Assert.False(login.User.HasPassword);

        await api.Post("api/auth/changePassword", new { newPassword = "first-pass" });

        Assert.True((await api.Me()).HasPassword);
        var withPassword = await api.Post<LoginResponse>("api/auth/login",
            new LoginRequest(login.User.Username, "first-pass", CoralApi.Desktop));
        Assert.Equal(login.User.Id, withPassword.User.Id);

        using (var again = await api.Http.PostAsJsonAsync("api/auth/changePassword", new { newPassword = "second-pass" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
            Assert.Contains("Current password is incorrect", await again.Content.ReadAsStringAsync());
        }

        using (var empty = await api.Http.PostAsJsonAsync("api/auth/changePassword",
                   new { currentPassword = "first-pass", newPassword = "" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        }

        await api.Post("api/auth/changePassword", new { currentPassword = "first-pass", newPassword = "second-pass" });
        await server.Stop();
    }
}
