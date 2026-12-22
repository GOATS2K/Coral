using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

[CollectionDefinition(nameof(OnThisComputer))]
public class OnThisComputer : ICollectionFixture<FirstStart>;

/// <summary>
/// The app's first start on the empty data folder, once for all tests, through the shell as the user does it: the
/// choice, "Use this computer" while another built-in server holds the folder (the problem), then again with the
/// folder free: the owner signs in, the folder picker adds tests/Content, and Home shows its albums. Then the app closes.
/// </summary>
public sealed class FirstStart : IAsyncLifetime
{
    public bool WelcomeShown { get; private set; }
    public LocalProblem InUseProblem { get; private set; }
    public List<string> FilesWhileInUse { get; private set; } = [];
    public bool SignedInOnThisComputer { get; private set; }
    public bool BuiltIn { get; private set; }
    public UserDto Owner { get; private set; } = null!;
    public IReadOnlyList<SimpleAlbumDto> Albums { get; private set; } = [];
    public bool HomeHasAlbums { get; private set; }
    public LibraryChoice? Library { get; private set; }
    public bool FolderFreeAfterClose { get; private set; }

    public async Task InitializeAsync()
    {
        var app = AppShell.Create();
        var shell = app.Shell;
        await shell.Start();
        WelcomeShown = shell.ShowsWelcome && !shell.IsSignedIn;

        // Another built-in server (another process) has the folder: it can't be reached, so it's a problem.
        using (var other = DataFolderLock.Acquire(TestFolders.Data))
        {
            other.WriteServerFile(DataFolderHolderKind.Embedded, []);
            await shell.Welcome!.UseThisComputerCommand.ExecuteAsync(null);
            InUseProblem = shell.Welcome!.Problem;
            FilesWhileInUse = Directory.EnumerateFileSystemEntries(TestFolders.Data).Select(Path.GetFileName).Order().ToList()!;
        }

        await shell.Welcome!.TryAgainCommand.ExecuteAsync(null);
        SignedInOnThisComputer = shell is { IsSignedIn: true, UsesThisComputer: true, ShowsWelcome: false };
        BuiltIn = shell.OnThisComputer;
        Owner = await shell.Api!.Me();
        Albums = await EmbeddedTests.Library.WaitForAlbums(shell.Api!);
        var home = shell.CurrentPage as HomePageViewModel;
        await AppShell.Until(() => home is { IsLoading: false, Sections.Count: > 0 }, "Home's albums");
        HomeHasAlbums = home!.Sections.Count > 0 && !home.NoMusic;
        Library = new PreferencesStore(AppShell.AppData).Load().Library;

        await app.Close();
        try
        {
            DataFolderLock.Acquire(TestFolders.Data).Dispose();
            FolderFreeAfterClose = true;
        }
        catch (DataFolderInUseException)
        {
            FolderFreeAfterClose = false;
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
