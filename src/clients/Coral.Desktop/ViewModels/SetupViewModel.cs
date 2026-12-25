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
/// then "Add your music" (the wizard). When the server stops answering, "Can’t reach Coral" takes
/// the form's place, and what the user typed stays (the password is cleared). Each command runs on the UI thread; the
/// retry ends once this setup is no longer the shell's.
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
    partial void OnStepChanged(SetupStep value)
    {
        OnPropertyChanged(nameof(Title));
        if (value == SetupStep.Music) Music = new AddMusicWizard(Shell, Added, GoDown);
    }

    // Step 1
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ContinueCommand))] private string _username = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ContinueCommand))] private string _password = "";
    [ObservableProperty] private bool _showPassword;
    /// <summary>Ring and warning on Username (the server refused the name).</summary>
    [ObservableProperty] private bool _usernameProblem;

    /// <summary>Step 2: the wizard. It is kept while the server is away.</summary>
    [ObservableProperty] private AddMusicWizard? _music;

    /// <summary>The line under the group, in the error colour.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string? _message;
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>The server isn't answering: "Can’t reach Coral" and Try again in place of the form.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsAccountForm), nameof(IsMusicForm), nameof(Form))] private bool _down;
    public bool Form => !Down;

    /// <summary>For tests: how often Try again runs by itself while the server is down.</summary>
    internal TimeSpan RetryEvery { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>For tests: the retry loop, to wait on.</summary>
    internal Task Retrying { get; private set; } = Task.CompletedTask;

    private HttpMessageHandler? Handler => Shell.SignIn.Handler;
    /// <summary>This setup is still the one on screen.</summary>
    private bool IsOpen => Shell.Setup == this;

    private bool CanContinue() => Username.Trim().Length > 0 && Password.Length > 0;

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
        await Asked(async () =>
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
        }, "create the first user", e =>
        {
            // Someone else finished the setup meanwhile.
            if (e.Status is HttpStatusCode.Forbidden && IsOpen) Shell.LeaveSetup(username, setUpByOthers: true);
            UsernameProblem = e.Status is HttpStatusCode.BadRequest;
        });
    }

    /// <summary>A failure shows under the form; a server that stopped answering shows Down.</summary>
    /// <param name="refused">What else the server's own refusal changes.</param>
    private Task Asked(Func<Task> call, string what, Action<CoralApiException>? refused = null) => Guard.Run(call, what, e =>
    {
        if (e is CoralApiException { Unreachable: true })
        {
            GoDown();
            return;
        }
        Message = Guard.DialogText(e);
        if (e is CoralApiException answer) refused?.Invoke(answer);
    });

    /// <summary>The folders are in Coral: Home shows their scan.</summary>
    private void Added(MusicFoldersAddedDto? added)
    {
        if (!IsOpen) return;
        Later();
        Shell.MusicAdded(added);
    }

    /// <summary>"Add music later": setup ends on Home.</summary>
    [RelayCommand]
    private void Later()
    {
        if (!IsOpen) return;
        Shell.Setup = null;
        if (Shell.CurrentPage is HomePageViewModel home) home.Reload().Forget();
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
    /// Step 1 reads the status: still not set up → the form; set up meanwhile → the sign-in page. Step 2 asks for
    /// the folders: they answer → the wizard, with what was picked.
    /// </summary>
    // Can't fail: its own catch logs every error, and it runs again by itself.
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
            if (Music is not { } music) return;
            await music.Back();
            Down = false;
        }
        catch (Exception e)
        {
            // Still down: the next try runs on its own.
            Console.Error.WriteLine($"[Coral] setup try again: {(e is CoralApiException ? e.Message : e)}");
        }
    }
}
