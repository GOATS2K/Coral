using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>Setup's two steps: create the admin account, then add music folders.</summary>
public enum SetupStep
{
    Account,
    Music,
}

/// <summary>
/// First run of a server that isn't set up, in the app: "Create the admin account" (Username, Password, Continue),
/// then "Add your music" (the folders, an add row, Done). When the server stops answering, "Can’t reach Coral" takes
/// the form's place, and what the user typed stays (the password is cleared). Each command runs on the UI thread; the
/// retry and the scan watch end once this setup is no longer the shell's.
/// </summary>
public sealed partial class SetupViewModel(ShellViewModel shell, Uri server, string typedServer) : ObservableObject
{
    public ShellViewModel Shell { get; } = shell;
    public Uri Server { get; } = server;
    /// <summary>The server as the user typed it, shown under the step title.</summary>
    public string ServerAddress { get; } = typedServer.Trim();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsAccount), nameof(IsMusic), nameof(IsAccountForm), nameof(IsMusicForm))]
    private SetupStep _step = SetupStep.Account;
    public bool IsAccount => Step == SetupStep.Account;
    public bool IsMusic => Step == SetupStep.Music;
    public bool IsAccountForm => IsAccount && !Down;
    public bool IsMusicForm => IsMusic && !Down;
    public string Title => Step == SetupStep.Account ? "Create the admin account" : "Add your music";
    partial void OnStepChanged(SetupStep value) => OnPropertyChanged(nameof(Title));

    // Step 1
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ContinueCommand))] private string _username = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ContinueCommand))] private string _password = "";
    [ObservableProperty] private bool _showPassword;
    /// <summary>Ring and warning on Username (the server refused the name).</summary>
    [ObservableProperty] private bool _usernameProblem;

    // Step 2
    public ObservableCollection<FolderRow> Folders { get; } = [];
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(AddCommand))] private string _newPath = "";
    /// <summary>The add row's placeholder follows the server's OS.</summary>
    [ObservableProperty] private string _folderPlaceholder = "/path/to/music";
    /// <summary>The server runs on this computer: the add row offers the system's folder picker.</summary>
    [ObservableProperty] private bool _canPickFolder;

    /// <summary>The line under the group, in the error colour.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string? _message;
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>The server isn't answering: "Can’t reach Coral" and Try again in place of the form.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsAccountForm), nameof(IsMusicForm), nameof(Form))] private bool _down;
    public bool Form => !Down;

    /// <summary>For tests: how often Try again runs by itself while the server is down, and how often a scan is read.</summary>
    internal TimeSpan RetryEvery { get; set; } = TimeSpan.FromSeconds(10);
    internal TimeSpan WatchEvery { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>For tests: the latest step 2 load, the scan watch and the retry loop, to wait on.</summary>
    internal Task Loading { get; private set; } = Task.CompletedTask;
    internal Task Watching { get; private set; } = Task.CompletedTask;
    internal Task Retrying { get; private set; } = Task.CompletedTask;

    private HttpMessageHandler? Handler => Shell.SignIn.Handler;
    /// <summary>This setup is still the one on screen.</summary>
    private bool IsOpen => Shell.Setup == this;

    private bool CanContinue() => Username.Trim().Length > 0 && Password.Length > 0;
    private bool CanAdd() => !string.IsNullOrWhiteSpace(NewPath);

    partial void OnUsernameChanged(string value) => UsernameProblem = false;

    [RelayCommand] private void TogglePassword() => ShowPassword = !ShowPassword;

    /// <summary>
    /// Creates the admin account. The session is saved at once, so a restart opens the app signed in; Home loads behind
    /// this view while step 2 shows.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanContinue))]
    private async Task Continue()
    {
        Message = null;
        UsernameProblem = false;
        var username = Username.Trim();
        try
        {
            var login = await CoralApi.Register(Server, username, Password, Handler);
            Password = "";
            if (!IsOpen) return;
            var problem = await Shell.SignedIn(Server, ServerAddress, login, stillOpen: () => IsOpen);
            if (!IsOpen) return;
            if (problem is not null)
            {
                Message = problem;
                return;
            }
            Step = SetupStep.Music;
            Loading = LoadMusic();
            await Loading;
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            GoDown();
        }
        catch (CoralApiException e) when (e.Status is HttpStatusCode.Forbidden)
        {
            // Someone else finished the setup meanwhile.
            if (IsOpen) Shell.LeaveSetup(username, setUpByOthers: true);
        }
        catch (CoralApiException e) when (e.Status is HttpStatusCode.BadRequest)
        {
            UsernameProblem = true;
            Message = e.Message;
        }
        catch (CoralApiException e)
        {
            Message = e.Message;
        }
    }

    /// <summary>Step 2's data: whether the picker is offered, the placeholder, the folders. Unreachable → Down.</summary>
    private async Task LoadMusic()
    {
        if (Shell.Api is not { } api) return;
        try
        {
            Show(api, await ReadMusic(api));
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            GoDown();
        }
        catch (CoralApiException e)
        {
            Message = e.Message;
        }
    }

    /// <summary>Sets whether the picker is offered and the placeholder, and answers the folders.</summary>
    private async Task<IReadOnlyList<MusicFolderDto>> ReadMusic(ICoralApi api)
    {
        CanPickFolder = await LocalServer.IsLocalAsync(api.Base);
        FolderPlaceholder = MusicFoldersPageViewModel.PlaceholderFor(await MusicFoldersPageViewModel.ServerOs(api), CanPickFolder);
        return await api.MusicFolders();
    }

    private DateTime _readUntil;

    /// <summary>The hub told of a scan (an older server lists it only once counted): the rows follow it.</summary>
    internal void ScanHeard()
    {
        if (IsOpen && !Down && Shell.Api is { } api && Watching.IsCompleted) Watching = Watch(api);
    }

    /// <summary>The folder rows; while a scan runs or waits, the watch follows it.</summary>
    private async Task Reload(ICoralApi api) => Show(api, await api.MusicFolders());

    private void Show(ICoralApi api, IReadOnlyList<MusicFolderDto> folders)
    {
        if (!IsOpen) return;
        Folders.Clear();
        foreach (var f in folders) Folders.Add(new FolderRow(f.Path, MusicFoldersPageViewModel.Detail(f)));
        if ((folders.Any(FolderScans.Busy) || DateTime.UtcNow < _readUntil) && Watching.IsCompleted) Watching = Watch(api);
    }

    private async Task Watch(ICoralApi api)
    {
        try
        {
            while (IsOpen && !Down)
            {
                await Task.Delay(WatchEvery);
                if (!IsOpen || Down) return;
                var folders = await api.MusicFolders();
                Show(api, folders);
                if (!folders.Any(FolderScans.Busy) && DateTime.UtcNow >= _readUntil) return;
            }
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            GoDown();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] setup folders: {e.Message}");
        }
    }

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private Task Add() => AddFolder(Typed);

    private string Typed => MusicFoldersPageViewModel.TypedPath(NewPath, CanPickFolder);

    /// <summary>The folder from the system's folder picker (a server on this computer): it is added at once.</summary>
    public Task AddPicked(string path) => AddFolder(path);

    private async Task AddFolder(string path)
    {
        if (Shell.Api is not { } api) return;
        Message = null;
        try
        {
            var folder = await api.AddMusicFolder(path);
            _readUntil = FolderScans.ReadUntil(folder);
            if (Typed == path) NewPath = "";
            await Reload(api);
            // A large folder: the GPU offer opens over this step; its scan starts once the offer closes.
            if (folder is { GpuOffer: { } offer } && IsOpen)
                Shell.OpenGpuOffer(offer.DownloadBytes, GpuOfferStart.Offer, () =>
                {
                    if (IsOpen && !Down) Loading = LoadMusic();
                });
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            GoDown();
        }
        catch (CoralApiException e)
        {
            Message = e.Message;
        }
    }

    /// <summary>Setup ends; Home shows the scan or the empty state.</summary>
    [RelayCommand]
    private void Done()
    {
        if (!IsOpen) return;
        Shell.Setup = null;
        if (Shell.CurrentPage is HomePageViewModel home) _ = home.Reload();
        else Shell.GoHomeCommand.Execute(null);
    }

    /// <summary>Back to the sign-in page, with the username kept.</summary>
    [RelayCommand]
    private void ChangeServer()
    {
        if (IsOpen) Shell.LeaveSetup(Username.Trim(), setUpByOthers: false);
    }

    /// <summary>The server stopped answering: the password goes, and Try again runs every <see cref="RetryEvery"/>.</summary>
    private void GoDown()
    {
        Password = "";
        Message = null;
        if (!IsOpen || Down) return;
        Down = true;
        Retrying = RetryWhileDown();
    }

    private async Task RetryWhileDown()
    {
        while (IsOpen && Down)
        {
            await Task.Delay(RetryEvery);
            if (IsOpen && Down && TryAgainCommand.CanExecute(null)) await TryAgainCommand.ExecuteAsync(null);
        }
    }

    /// <summary>
    /// Step 1 reads the status: still not set up → the form; set up meanwhile → the sign-in page. Step 2 reloads the
    /// folders: they answer → the form.
    /// </summary>
    [RelayCommand]
    private async Task TryAgain()
    {
        try
        {
            if (Step == SetupStep.Account)
            {
                var status = await CoralApi.Status(Server, Handler);
                if (!IsOpen) return;
                if (status.RequiresSetup) Down = false;
                else Shell.LeaveSetup(Username.Trim(), setUpByOthers: true);
                return;
            }
            if (Shell.Api is not { } api) return;
            var folders = await ReadMusic(api);
            if (!IsOpen) return;
            Down = false;
            Show(api, folders);
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            // Still down: the next try runs on its own.
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] setup try again: {e.Message}");
        }
    }
}
