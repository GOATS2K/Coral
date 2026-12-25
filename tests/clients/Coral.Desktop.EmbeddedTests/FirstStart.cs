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
/// folder free: the owner signs in, the wizard adds tests/Content, and Home shows its albums. Then the app closes.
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

    /// <summary>What Home's scan card said while the folder was read; null when it was gone.</summary>
    public List<string?> ScanLines { get; } = [];
    public LibraryChoice? Library { get; private set; }
    public bool FolderFreeAfterClose { get; private set; }

    /// <summary>The tokens this start signed in with (in memory only).</summary>
    public List<string> Tokens { get; } = [];

    public async Task InitializeAsync()
    {
        var app = AppShell.Create();
        var shell = app.Shell;
        shell.Scans.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryScans.Line)) ScanLines.Add(shell.Scans.Line);
        };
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
        // The empty library opens the wizard over Home: the folder window, Add, Done.
        var wizard = (AddMusicWizard)shell.Modal!;
        await wizard.ChooseFoldersCommand.ExecuteAsync(null);
        wizard.AddCommand.Execute(null);
        await wizard.DoneCommand.ExecuteAsync(null);
        Owner = await shell.Api!.Me();
        Albums = await EmbeddedTests.Library.WaitForAlbums(shell.Api!);
        var home = shell.CurrentPage as HomePageViewModel;
        await AppShell.Until(() => home is { IsLoading: false, Sections.Count: > 0 }, "Home's albums");
        // No analysis runs here (no model), so the scan never completes; the card goes all the same.
        await AppShell.Until(() => ScanLines is [.., null], "the scan card to go");
        HomeHasAlbums = home!.Sections.Count > 0 && !home.NoMusic;
        Library = new PreferencesStore(AppShell.AppData).Load().Library;
        var login = await app.Local.SignIn();
        Tokens.Add(login.AccessToken!);
        if (login.RefreshToken is { } refresh) Tokens.Add(refresh);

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
