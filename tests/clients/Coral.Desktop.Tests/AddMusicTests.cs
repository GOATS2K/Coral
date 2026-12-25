using System.Net;
using Avalonia.Headless.XUnit;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The wizard that adds music, on the fake API: picking, counting, Done, its problems and a lost answer.</summary>
[Collection(nameof(Snapshots))]
public class AddMusicTests : IDisposable
{
    private readonly ICoralApi _api = Gpus.Api(Gpus.Status(GpuStateDto.None));
    private readonly List<AddMusicFoldersRequest> _batches = [];
    private readonly List<MusicFolderDto> _folders = [];
    /// <summary>What the next Done fails with; its folders are added first when <see cref="_addedAllTheSame"/>.</summary>
    private CoralApiException? _fails;
    private bool _addedAllTheSame;

    public AddMusicTests()
    {
        AddMusicWizard.CountEvery = TimeSpan.FromMilliseconds(20);
        AddMusicWizard.TypingPause = TimeSpan.FromMilliseconds(20);
        AddMusicWizard.RetryAway = TimeSpan.FromMilliseconds(20);
        _api.MusicFolders(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<MusicFolderDto>>(_folders.ToList()));
        _api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            var request = ci.Arg<AddMusicFoldersRequest>();
            _batches.Add(request);
            var added = request.Folders.Select(f => Folder(f.Path, f.AlbumsWithoutName)).ToList();
            if (_fails is null || _addedAllTheSame) _folders.AddRange(added);
            return _fails is { } e ? Task.FromException<MusicFoldersAddedDto>(e) : Task.FromResult(new MusicFoldersAddedDto { Folders = added });
        });
    }

    public void Dispose()
    {
        AddMusicWizard.CountEvery = TimeSpan.FromSeconds(1);
        AddMusicWizard.TypingPause = TimeSpan.FromMilliseconds(250);
        AddMusicWizard.RetryAway = TimeSpan.FromSeconds(3);
    }

    private static MusicFolderDto Folder(string path, AlbumsWithoutName? names = null) => new()
    {
        Id = Guid.NewGuid(), Path = path, TrackCount = 0, LastScan = DateTimeOffset.UnixEpoch, AlbumsWithoutName = names, ScanHeld = false,
    };

    private static CoralApiException Failed(string error, params FolderProblem[] problems) =>
        new(new ApiError { Error = error }, HttpStatusCode.BadRequest) { FolderProblems = problems };

    private sealed record Opened(ShellViewModel Shell, AddMusicWizard Wizard);

    private async Task<Opened> Open(bool thisComputer = false, DeviceOs os = DeviceOs.Linux)
    {
        _api.SystemInfo(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SystemInfoDto { CpuCores = 4, MaxConcurrentInstances = 2, Os = os }));
        var ui = await ViewShell.Create(_api, name: "add-music");
        ui.Shell.UsesThisComputer = thisComputer;
        ui.Shell.OpenAddMusic();
        var wizard = Assert.IsType<AddMusicWizard>(ui.Shell.Modal);
        await wizard.Opening;
        return new Opened(ui.Shell, wizard);
    }

    private static void Pick(AddMusicWizard wizard, params string[] paths)
    {
        foreach (var path in paths)
        {
            wizard.Path = path;
            wizard.Enter();
        }
    }

    [AvaloniaFact]
    public async Task TheServersFoldersDownAndUp()
    {
        _api.RootDirectories(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["/"]));
        _api.ListDirectories("/", Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(["/music"]));
        _api.ListDirectories("/root", Arg.Any<CancellationToken>()).Returns(
            Task.FromException<IReadOnlyList<string>>(new CoralApiException(new ApiError { Error = "Coral can’t open this folder." }, HttpStatusCode.BadRequest)));
        var (_, wizard) = await Open();
        await Gpus.Pump(() => wizard.Directories is [{ Path: "/", Up: false }]);
        await wizard.GoCommand.ExecuteAsync(wizard.Directories[0]);
        Assert.Equal(["Up one folder", "music"], wizard.Directories.Select(d => d.Name));
        await wizard.GoCommand.ExecuteAsync(wizard.Directories[1]);
        Assert.Equal("/music", wizard.Path);
        Assert.Equal("No folders in here.", wizard.DirectoriesNote);
        await wizard.GoCommand.ExecuteAsync(wizard.Directories[0]);
        Assert.Equal("/", wizard.Path);
        await wizard.GoCommand.ExecuteAsync(wizard.Directories[0]);
        Assert.Equal("", wizard.Path);
        wizard.Path = "/root";
        await Gpus.Pump(() => wizard.DirectoriesNote == "Coral can’t open this folder.");
        Assert.True(Assert.Single(wizard.Directories).Up);
    }

    [AvaloniaFact]
    public async Task TheFolderListComesWhenTheServerIsBack()
    {
        var away = true;
        _api.RootDirectories(Arg.Any<CancellationToken>()).Returns(_ => away
            ? Task.FromException<IReadOnlyList<string>>(Gpus.Unreachable())
            : Task.FromResult<IReadOnlyList<string>>(["/"]));
        var (shell, wizard) = await Open();
        await Gpus.Pump(() => wizard.DirectoriesNote is not null);
        away = false;
        await Gpus.Pump(() => wizard.Directories is [{ Path: "/" }]);
        Assert.Null(wizard.DirectoriesNote);
        shell.Offline = false;
    }

    [Theory]
    [InlineData("/music", "/")]
    [InlineData("/music/a/", "/music")]
    [InlineData("/", "")]
    [InlineData(@"C:\Music\a", @"C:\Music")]
    [InlineData(@"C:\Music", "C:")]
    [InlineData("C:", "")]
    [InlineData(@"\\nas\music\a", @"\\nas\music")]
    [InlineData(@"\\nas\music", "")]
    public void TheFolderAbove(string path, string parent) => Assert.Equal(parent, AddMusicWizard.ParentOf(path));

    [AvaloniaFact]
    public async Task ATypedFolderIsListedOnceAfterTheTyping()
    {
        var (_, wizard) = await Open();
        foreach (var path in new[] { "/m", "/mu", "/music" }) wizard.Path = path;
        await Gpus.Pump(() => _api.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(ICoralApi.ListDirectories)));
        await _api.Received(1).ListDirectories(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _api.Received(1).ListDirectories("/music", Arg.Any<CancellationToken>());
    }

    [AvaloniaTheory]
    [InlineData(DeviceOs.Linux, "/srv/Music", "/srv/music", false)]
    [InlineData(DeviceOs.Linux, "/srv/music", "/srv/music/", true)]
    [InlineData(DeviceOs.MacOS, "/Users/me/Music", "/users/me/music", true)]
    [InlineData(DeviceOs.Windows, @"C:\Music", "c:/music/", true)]
    public async Task FoldersInCoralAreKnownAsTheServerComparesThem(DeviceOs os, string inCoral, string typed, bool known)
    {
        _folders.Add(Folder(inCoral));
        var (_, wizard) = await Open(os: os);
        wizard.Path = typed;
        Assert.Equal(known ? "In Coral" : "Add", wizard.AddLabel);
        Assert.Equal(!known, wizard.AddCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task EnterAddsThenWithAnEmptyFieldItIsDone()
    {
        var (shell, wizard) = await Open();
        Assert.False(wizard.DoneCommand.CanExecute(null));
        wizard.Path = "/srv/a";
        wizard.UseUnknownAlbumCommand.Execute(null);
        wizard.Enter();
        Assert.False(wizard.UnknownAlbum);
        // One that is on the list: Enter does nothing.
        wizard.Path = "/srv/a/";
        Assert.Equal("Added", wizard.AddLabel);
        wizard.Enter();
        Assert.Single(wizard.Picked);
        Assert.Empty(_batches);
        Pick(wizard, "/srv/b");
        wizard.Enter();
        await Gpus.Pump(() => shell.Modal is null);
        Assert.Equal(
            [
                new AddMusicFolderRequest { Path = "/srv/a", AlbumsWithoutName = AlbumsWithoutName.UnknownAlbum },
                new AddMusicFolderRequest { Path = "/srv/b", AlbumsWithoutName = AlbumsWithoutName.FolderName },
            ], Assert.Single(_batches).Folders);
    }

    [AvaloniaFact]
    public async Task CountsUntilDoneAndStopsWhenTheWizardCloses()
    {
        var found = 0;
        _api.CountMusic("/srv/a", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(new FolderCount { Path = "/srv/a", Found = found += 1_000, Done = found >= 3_000 }));
        _api.CountMusic("/srv/b", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(new FolderCount { Path = "/srv/b", Found = 7, Done = false }));
        var (shell, wizard) = await Open();
        Pick(wizard, "/srv/a", "/srv/b");
        Assert.Equal($"Counting · {1_000:N0}", wizard.Picked[0].Detail);
        await Gpus.Pump(() => wizard.Picked[0].Detail == $"{3_000:N0} tracks");
        Assert.True(wizard.DoneCommand.CanExecute(null)); // /srv/b still counts

        shell.CloseModalCommand.Execute(null);
        Assert.Null(shell.Modal);
        await Task.Delay(60);
        _api.ClearReceivedCalls();
        await Task.Delay(100);
        await _api.DidNotReceive().CountMusic(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Empty(_batches);
    }

    [AvaloniaFact]
    public async Task ProblemsShowAtTheirFoldersAndTheListStays()
    {
        var (shell, wizard) = await Open();
        Pick(wizard, "/srv", "/srv/a", "/mnt");
        _fails = Failed("No folder was added.",
            new FolderProblem { Path = "/srv/a", Reason = FolderProblemReason.InsideMusicFolder, Message = "This folder is inside /srv, which is also in the list." },
            new FolderProblem { Path = "/mnt", Reason = FolderProblemReason.CantOpen, Message = "Coral can’t open this folder." });
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.Same(wizard, shell.Modal);
        Assert.Null(wizard.Message);
        Assert.Equal([null, "This folder is inside /srv, which is also in the list.", "Coral can’t open this folder."], wizard.Picked.Select(f => f.Error));

        // The problem between two folders goes with one of them. The other is about its folder.
        wizard.RemoveCommand.Execute(wizard.Picked[0]);
        Assert.Equal([null, "Coral can’t open this folder."], wizard.Picked.Select(f => f.Error));

        _fails = new CoralApiException(new ApiError { Error = "Something went wrong." }, HttpStatusCode.InternalServerError);
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.Equal("Something went wrong.", wizard.Message);
        Assert.Equal(2, wizard.Picked.Count);
    }

    [AvaloniaFact]
    public async Task CombineTakesTheFoldersInsideIntoThisOneWithTheNextDone()
    {
        FolderProblem Contains(string message, params string[]? folders) =>
            new() { Path = "/srv", Reason = FolderProblemReason.ContainsMusicFolder, Message = message, Folders = folders };
        var (shell, wizard) = await Open();
        Pick(wizard, "/srv", "/mnt");
        var folder = wizard.Picked[0];
        // Folders that overlap can't be combined: the line alone
        _fails = Failed("No folder was added.", Contains("Coral already has /srv/House, which is inside this folder.", null));
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.True(folder.HasError);
        Assert.False(folder.CanCombine);

        _fails = Failed("No folder was added.", Contains("Coral already has /srv/House, which is inside this folder.", "/srv/House"));
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.True(folder.CanCombine);
        Assert.Null(folder.CombineNote);
        folder.Combine();
        Assert.Equal((false, null, "Coral combines it with House. Plays, favourites and playlists stay."), (folder.CanCombine, folder.Error, folder.CombineNote));

        // Another folder came meanwhile: asked again
        _fails = Failed("No folder was added.", Contains("Coral already has 2 folders inside this folder.", "/srv/House", "/srv/Techno"));
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.Equal((true, "Coral already has 2 folders inside this folder.", null), (folder.CanCombine, folder.Error, folder.CombineNote));
        folder.Combine();
        Assert.Equal("Coral combines it with 2 folders. Plays, favourites and playlists stay.", folder.CombineNote);
        _fails = null;
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.NotSame(wizard, shell.Modal);
        Assert.Equal([null, null, "/srv/House", "/srv/House /srv/Techno"], _batches.Select(b => b.Folders[0].CombineWith is { } w ? string.Join(' ', w) : null));
        Assert.All(_batches, b => Assert.Null(b.Folders[1].CombineWith));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DoneWithNoAnswerLooksWhetherCoralHasTheFolders(bool added)
    {
        _api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Gpus.Status(GpuStateDto.Available, held: 1)));
        var (shell, wizard) = await Open();
        shell.IsAdmin = true;
        Pick(wizard, "/srv/a");
        _fails = Gpus.Unreachable();
        _addedAllTheSame = added;
        await wizard.DoneCommand.ExecuteAsync(null);
        if (added)
        {
            // Its scan waits for the GPU answer: the offer shows, as after an answer.
            await Gpus.Pump(() => shell.Modal is GpuOfferDialog);
            return;
        }
        Assert.Same(wizard, shell.Modal);
        Assert.StartsWith("Couldn’t reach the server.", wizard.Message);
        Assert.Single(wizard.Picked);
        shell.Offline = false;
    }

    /// <summary>An error Coral has no words for never ends the app: the wizard says so and stays.</summary>
    [AvaloniaFact]
    public async Task AnUnexpectedErrorShowsInTheWizard()
    {
        _api.RootDirectories(Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("no")));
        _api.CountMusic("/srv/a", Arg.Any<CancellationToken>()).Returns(Task.FromException<FolderCount>(new InvalidOperationException("no")));
        _api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MusicFoldersAddedDto>(new InvalidOperationException("no")));
        var (shell, wizard) = await Open();
        await Gpus.Pump(() => wizard.DirectoriesNote == "Something went wrong.");
        Pick(wizard, "/srv/a");
        await Gpus.Pump(() => wizard.Picked[0].Error == "Something went wrong.");
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.Equal("Something went wrong.", wizard.Message);
        Assert.Same(wizard, shell.Modal);
        Assert.True(wizard.DoneCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task ABusyWizardStaysOpen()
    {
        var answer = new TaskCompletionSource<MusicFoldersAddedDto>();
        _api.AddMusicFolders(Arg.Any<AddMusicFoldersRequest>(), Arg.Any<CancellationToken>()).Returns(answer.Task);
        var (shell, wizard) = await Open();
        Pick(wizard, "/srv/a");
        var done = wizard.DoneCommand.ExecuteAsync(null);
        Assert.False(wizard.DoneCommand.CanExecute(null));
        shell.CloseModalCommand.Execute(null);
        wizard.RemoveCommand.Execute(wizard.Picked[0]);
        Assert.Same(wizard, shell.Modal);
        Assert.Single(wizard.Picked);
        answer.SetResult(new MusicFoldersAddedDto { Folders = [Folder("/srv/a")] });
        await done;
        Assert.Null(shell.Modal);
    }

    [AvaloniaFact]
    public async Task OnThisComputerOneChosenFolderGoesInTheField()
    {
        var (shell, wizard) = await Open(thisComputer: true);
        Assert.True(wizard.UsesPicker);
        shell.PickFolders = () => Task.FromResult<IReadOnlyList<string>>([]);
        await wizard.ChooseFoldersCommand.ExecuteAsync(null);
        Assert.False(wizard.Picking);
        shell.PickFolders = () => Task.FromResult<IReadOnlyList<string>>(["/home/me/Music"]);
        await wizard.ChooseFoldersCommand.ExecuteAsync(null);
        Assert.Equal("/home/me/Music", wizard.Path);
        Assert.False(wizard.HasChosen);
        await _api.DidNotReceive().ListDirectories(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task OnThisComputerSeveralChosenFoldersGetOneChoice()
    {
        _folders.Add(Folder("/home/me/c"));
        var (shell, wizard) = await Open(thisComputer: true);
        shell.PickFolders = () => Task.FromResult<IReadOnlyList<string>>(["/home/me/a", "/home/me/b", "/home/me/c"]);
        await wizard.ChooseFoldersCommand.ExecuteAsync(null);
        Assert.Equal(3, wizard.Chosen.Count);
        Assert.True(wizard.Picking);
        wizard.UseUnknownAlbumCommand.Execute(null);
        wizard.Enter();
        Assert.Empty(wizard.Chosen);
        // The one in Coral needs no Add.
        Assert.Equal(["/home/me/a", "/home/me/b"], wizard.Picked.Select(f => f.Path));
        Assert.All(wizard.Picked, f => Assert.Equal(AlbumsWithoutName.UnknownAlbum, f.Names));
    }

    /// <summary>The server doesn't know "~": the count, "In Coral" and Done get the whole path.</summary>
    [AvaloniaFact]
    public async Task OnThisComputerTildeIsTheHomeFolder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _folders.Add(Folder(Path.Join(home, "/Old")));
        var (_, wizard) = await Open(thisComputer: true);
        wizard.Path = "~/Old";
        Assert.Equal("In Coral", wizard.AddLabel);
        Pick(wizard, " ~/Music ");
        await _api.Received().CountMusic(Path.Join(home, "/Music"), Arg.Any<CancellationToken>());
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.Equal(Path.Join(home, "/Music"), Assert.Single(Assert.Single(_batches).Folders).Path);
    }

    /// <summary>A first start where libmpv didn't load: its dialog stays, and the wizard comes after it.</summary>
    [AvaloniaFact]
    public async Task TheWizardWaitsForTheDialogThatIsOpen()
    {
        var ui = await ViewShell.Create(_api, name: "add-music");
        var noAudio = new AudioEngineDialog(new Playback.AudioEngineFailure(Playback.AudioEngineProblem.NotFound, "libmpv-2.dll", []), () => { });
        ui.Shell.Modal = noAudio;
        ui.Shell.OpenAddMusic();
        Assert.Same(noAudio, ui.Shell.Modal);
        ui.Shell.CloseModalCommand.Execute(null);
        Assert.IsType<AddMusicWizard>(ui.Shell.Modal);
        // Once: closing the wizard opens no other.
        ui.Shell.CloseModalCommand.Execute(null);
        Assert.Null(ui.Shell.Modal);
    }

    /// <summary>Home's button opens the wizard over Home, with every server.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HomesButtonOpensTheWizardOverHome(bool thisComputer)
    {
        var ui = await ViewShell.Create(_api, name: "add-music");
        ui.Shell.UsesThisComputer = thisComputer;
        var home = new HomePageViewModel(ui.Shell);
        ui.Shell.Navigate(home);
        home.AddMusicFolderCommand.Execute(null);
        Assert.Equal(thisComputer, Assert.IsType<AddMusicWizard>(ui.Shell.Modal).UsesPicker);
        Assert.Same(home, ui.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task AClickOnAFolderChangesItsAlbumsWithoutAName()
    {
        _folders.Add(Folder("/srv/music", AlbumsWithoutName.FolderName));
        var ui = await ViewShell.Create(_api, name: "add-music");
        var page = new MusicFoldersPageViewModel(ui.Shell);
        ui.Shell.Navigate(page);
        await Gpus.Pump(() => page.Folders.Count == 1);
        page.OpenCommand.Execute(page.Folders[0]);
        var dialog = Assert.IsType<MusicFolderDialog>(ui.Shell.Modal);
        Assert.False(dialog.SaveCommand.CanExecute(null));
        dialog.UseUnknownAlbumCommand.Execute(null);

        _api.ChangeMusicFolder(_folders[0].Id, AlbumsWithoutName.UnknownAlbum, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MusicFolderDto>(new CoralApiException(new ApiError { Error = "Coral doesn’t have this music folder." }, HttpStatusCode.NotFound)));
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Coral doesn’t have this music folder.", dialog.Message);
        Assert.Same(dialog, ui.Shell.Modal);

        _api.ChangeMusicFolder(_folders[0].Id, AlbumsWithoutName.UnknownAlbum, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(_folders[0] with { ScanHeld = true, AlbumsWithoutName = AlbumsWithoutName.UnknownAlbum }));
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Null(ui.Shell.Modal);
        Assert.Equal("Waiting to scan", page.Folders[0].Detail);
    }

    [AvaloniaFact]
    public async Task QuotationMarksAroundAPathComeOff()
    {
        _folders.Add(Folder(@"C:\Old"));
        var (_, wizard) = await Open(os: DeviceOs.Windows);
        wizard.Path = "\"C:\\Old\"";
        Assert.Equal("In Coral", wizard.AddLabel);
        wizard.Path = " \"C:\\Music\" ";
        await Gpus.Pump(() => _api.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(ICoralApi.ListDirectories) && c.GetArguments()[0] is @"C:\Music"));
        wizard.Enter();
        Assert.Equal(@"C:\Music", Assert.Single(wizard.Picked).Path);
        await _api.Received().CountMusic(@"C:\Music", Arg.Any<CancellationToken>());
        // Only the marks: nothing to add, and the field isn't empty.
        wizard.Path = "\"\"";
        wizard.Enter();
        Assert.Empty(_batches);
        wizard.Path = "";
        await wizard.DoneCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\Music", Assert.Single(Assert.Single(_batches).Folders).Path);
    }

    [Theory]
    [InlineData("/srv/music/Untrue", "/srv/music", "/Untrue")]
    [InlineData("/srv/music/", "/srv", "/music/")]
    [InlineData("/music", "", "/music")]
    [InlineData("/", "", "/")]
    [InlineData(@"C:\Music\a", @"C:\Music", @"\a")]
    [InlineData("C:", "", "C:")]
    public void ThePathAndTheFoldersOwnName(string path, string above, string name) =>
        Assert.Equal(new PathParts(above, name), AddMusicWizard.Split(path));
}
