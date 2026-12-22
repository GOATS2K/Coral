using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// The whole setup against a scratch Coral.Api with an empty data folder at CORAL_SETUP_SERVER (host:port; skipped
/// without it): Set up, the admin account, tests/Content added, the scan ends, Done, Home has albums.
/// The server can be set up only once, so start a new one for each run.
/// </summary>
public class SetupLiveTests
{
    [Fact]
    public async Task SetsUpAnEmptyServer()
    {
        if (Environment.GetEnvironmentVariable("CORAL_SETUP_SERVER") is not { Length: > 0 } server) return;
        ShellViewModel? shell = null;
        var player = new Coral.Desktop.Playback.Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        var sessions = Path.Combine(TestTemp.Root, "coral-setup-live", Guid.NewGuid().ToString("N"));
        shell = new ShellViewModel(player, new Services.SessionStore(sessions), null);
        shell.SignIn.AskDelay = TimeSpan.Zero;

        shell.SignIn.Server = server;
        await shell.SignIn.Asking;
        Assert.True(shell.SignIn.ServerNeedsSetup);
        await shell.SignIn.SubmitCommand.ExecuteAsync(null);
        var setup = Assert.IsType<SetupViewModel>(shell.Setup);

        setup.Username = "admin";
        setup.Password = "setup-live-password";
        await setup.ContinueCommand.ExecuteAsync(null);
        Assert.Null(setup.Message);
        Assert.Equal(SetupStep.Music, setup.Step);
        Assert.True(shell.IsSignedIn);
        // On this computer: the folder picker is offered.
        Assert.True(setup.CanPickFolder);

        var content = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Content"));
        Assert.True(Directory.Exists(content), content);
        setup.NewPath = content;
        await setup.AddCommand.ExecuteAsync(null);
        Assert.Null(setup.Message);
        Assert.Equal(content, Assert.Single(setup.Folders).Path);
        if (shell.Modal is GpuOfferDialog offer) await offer.NoCommand.ExecuteAsync(null);
        for (var i = 0; i < 300 && !setup.Watching.IsCompleted; i++) await Task.Delay(200);
        var folders = await shell.Api!.MusicFolders();
        for (var i = 0; i < 300 && folders.Any(f => f.Scan is { CompletedAt: null } || f.TrackCount == 0); i++)
        {
            await Task.Delay(200);
            folders = await shell.Api!.MusicFolders();
        }
        Assert.True(Assert.Single(folders).TrackCount > 0);

        setup.DoneCommand.Execute(null);
        Assert.Null(shell.Setup);
        Assert.IsType<HomePageViewModel>(shell.CurrentPage);
        var albums = await shell.Api!.AllAlbums();
        Assert.NotEmpty(albums);
        shell.SignOut();
    }
}
