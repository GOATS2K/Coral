using Coral.Configuration;
using Coral.Database;
using Coral.Dto.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Coral.Api.EmbeddedTests;

[CollectionDefinition(nameof(Embedded))]
public class Embedded : ICollectionFixture<LibraryFixture>;

/// <summary>
/// The first start of the built-in server on the empty folder <see cref="TestFolders.Data"/>, once for all tests:
/// a try while the folder is in use, then migrations, the owner, a scan of tests/Content, a playlist and a play.
/// It records what it saw, and stops the server.
/// </summary>
public sealed class LibraryFixture : IAsyncLifetime
{
    public static string Data => TestFolders.Data;

    /// <summary>What StartEmbedded threw while another process (this test) held the empty folder.</summary>
    public Exception? InUseOnEmptyFolder { get; private set; }

    /// <summary>The files in the empty folder after that try.</summary>
    public List<string> FilesAfterInUse { get; private set; } = [];

    public bool ConfigurationLoadedAfterInUse { get; private set; }

    public AuthStatusResponse FirstStatus { get; private set; } = null!;
    public string FirstHealth { get; private set; } = null!;
    public List<string> PendingMigrations { get; private set; } = [];
    public List<string> AppliedMigrations { get; private set; } = [];

    /// <summary>The library and the owner after the first start: every later start must see the same.</summary>
    public LibrarySnapshot Library { get; private set; } = null!;

    public static Task<EmbeddedCoral> Start() => CoralHost.StartEmbedded(new EmbeddedCoralOptions
    {
        DataDirectory = Data,
        ConfigureServices = NoModelDownload.Use,
    });

    public static CoralApi Api(EmbeddedCoral coral) =>
        new(new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress });

    public async Task InitializeAsync()
    {
        using (DataFolderLock.Acquire(Data))
        {
            InUseOnEmptyFolder = await Record.ExceptionAsync(Start);
            FilesAfterInUse = Directory.EnumerateFileSystemEntries(Data).Select(Path.GetFileName).ToList()!;
            ConfigurationLoadedAfterInUse = ApplicationConfiguration.IsLoaded;
        }

        await using var coral = await Start();
        using var api = Api(coral);
        FirstStatus = await api.Status();
        FirstHealth = await api.Http.GetStringAsync("api/health");
        await using (var scope = coral.App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoralDbContext>().Database;
            PendingMigrations = (await db.GetPendingMigrationsAsync()).ToList();
            AppliedMigrations = (await db.GetAppliedMigrationsAsync()).ToList();
        }

        api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
        await api.AddMusicFolderAndScan(TestFolders.Music);
        await api.AddPlaylistAndPlay();
        Library = await api.Snapshot();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
