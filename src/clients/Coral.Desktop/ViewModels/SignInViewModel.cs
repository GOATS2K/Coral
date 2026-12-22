using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Desktop sign-in: Server, Username, Password; the button stays disabled until all three are filled. When the server
/// allows local sign-in, Server alone is enough: with Username and Password both empty, Sign in uses it.
/// </summary>
public sealed partial class SignInViewModel(ShellViewModel shell) : ObservableObject
{
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _server = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _username = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _password = "";
    [ObservableProperty] private bool _showPassword;

    /// <summary>The server in Server said it allows local sign-in (asked once typing pauses).</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private bool _localAvailable;
    /// <summary>Sign in without a password: the server allows it and Username and Password are both empty.</summary>
    public bool IsLocalSignIn => LocalAvailable && Username.Trim().Length == 0 && Password.Length == 0;

    /// <summary>For tests: the HTTP handler of the sign-in calls (null: a real connection).</summary>
    internal HttpMessageHandler? Handler { get; set; }
    /// <summary>How long Server must stay the same before the page asks about local sign-in.</summary>
    internal TimeSpan AskDelay { get; set; } = TimeSpan.FromMilliseconds(400);
    /// <summary>The running ask, cancelled when Server changes.</summary>
    private CancellationTokenSource? _ask;
    /// <summary>Bumped on each ask; an answer counts only while its number is still the latest.</summary>
    private int _asked;
    /// <summary>The latest ask, for tests to wait on.</summary>
    internal Task Asking { get; private set; } = Task.CompletedTask;

    /// <summary>Ring and warning on Server.</summary>
    [ObservableProperty] private bool _serverProblem;
    /// <summary>Ring and warning on Password.</summary>
    [ObservableProperty] private bool _passwordProblem;
    /// <summary>The line under the group.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string? _message;
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    /// <summary>
    /// The server isn't set up: the address to finish it in a browser, as the user typed it with
    /// http:// added if they left it out, and where the link goes. Null otherwise.
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsNotSetUp), nameof(ShowsMessage))] private string? _setupAddress;
    public Uri? SetupUri { get; private set; }
    public bool IsNotSetUp => SetupAddress is not null;
    /// <summary>The plain message line (the not-set-up line has its own, with the link).</summary>
    public bool ShowsMessage => HasMessage && !IsNotSetUp;
    partial void OnMessageChanged(string? value) => OnPropertyChanged(nameof(ShowsMessage));

    /// <summary>The server in Server said it isn't set up: the button reads "Set up" and opens setup's first step.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SubmitLabel))] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private bool _serverNeedsSetup;
    public string SubmitLabel => ServerNeedsSetup ? "Set up" : "Sign in";
    /// <summary>A line under the group in the secondary colour ("This server isn’t set up yet.").</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNote))] private string? _note;
    public bool HasNote => !string.IsNullOrEmpty(Note);

    public bool CanSubmit => Server.Trim().Length > 0 && (ServerNeedsSetup || IsLocalSignIn || Username.Trim().Length > 0 && Password.Length > 0);

    partial void OnServerChanged(string value)
    {
        ServerProblem = false;
        CheckLocal();
    }

    /// <summary>
    /// Asks the server in Server whether it allows local sign-in, after <see cref="AskDelay"/>. Until it answers, Sign
    /// in needs a username and password. An answer for an address the user has since changed is dropped. This only
    /// changes whether Sign in is enabled; it never signs in.
    /// </summary>
    public void CheckLocal()
    {
        LocalAvailable = false;
        _ask?.Cancel();
        _ask?.Dispose();
        _ask = null;
        var version = Interlocked.Increment(ref _asked);
        if (CoralApi.Normalize(Server) is not { } server) return;
        _ask = new CancellationTokenSource();
        Asking = AskLocal(server, version, _ask.Token);
    }

    private async Task AskLocal(Uri server, int version, CancellationToken ct)
    {
        try
        {
            await Task.Delay(AskDelay, ct);
            if (shell.IsSignedIn) return;
            var available = await CoralApi.LocalSignInAvailable(server, Handler, ct);
            if (!ct.IsCancellationRequested && Volatile.Read(ref _asked) == version && !shell.IsSignedIn) LocalAvailable = available;
        }
        catch (OperationCanceledException)
        {
        }
    }
    partial void OnPasswordChanged(string value) => PasswordProblem = false;

    [RelayCommand] private void TogglePassword() => ShowPassword = !ShowPassword;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task Submit()
    {
        ServerProblem = PasswordProblem = false;
        Message = null;
        SetupAddress = null;
        if (CoralApi.Normalize(Server) is not { } server)
        {
            ServerProblem = true;
            Message = "Can’t reach this server";
            return;
        }
        var local = IsLocalSignIn;
        try
        {
            var login = local
                ? await CoralApi.LocalLogin(server, deviceId: null, Handler)
                : await CoralApi.Login(server, Username.Trim(), Password, deviceId: null, Handler);
            Password = "";
            shell.SignedIn(server, Server.Trim(), login);
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            ServerProblem = true;
            Message = "Can’t reach this server";
        }
        catch (CoralApiException e) when (local && e.Status is HttpStatusCode.Forbidden)
        {
            // The server refused it after all (it turned local sign-in off, or this address isn't trusted).
            Console.Error.WriteLine($"[Coral] local sign in refused: {e.Message}");
            LocalAvailable = false;
            PasswordProblem = true;
            Message = "Enter your username and password";
        }
        catch (CoralApiException e) when (e.Status is HttpStatusCode.Unauthorized)
        {
            PasswordProblem = true;
            Message = "Username or password is incorrect";
        }
        catch (CoralApiException e) when (e.NeedsSetup)
        {
            var typed = Server.Trim();
            var address = typed.Contains("://", StringComparison.Ordinal) ? typed : $"http://{typed}";
            SetupUri = server;
            SetupAddress = address;
            Message = $"This server isn’t set up yet. Finish setting it up in a browser at {address}.";
        }
        catch (CoralApiException e)
        {
            Message = e.Message;
        }
    }
}
