using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Desktop sign-in: Server, Username, Password; the button stays disabled until all three are filled. When the server
/// lets this device in without a password, a card takes the place of Username and Password, and Server alone is enough.
/// </summary>
public sealed partial class SignInViewModel(ShellViewModel shell) : ObservableObject
{
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _server = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _username = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _password = "";
    [ObservableProperty] private bool _showPassword;

    /// <summary>The server in Server said it allows local sign-in (asked once typing pauses).</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    [NotifyPropertyChangedFor(nameof(IsLocalSignIn), nameof(LocalText))]
    private bool _localAvailable;
    /// <summary>The user chose Username and Password, by the button under Sign in or by typing before the server answered.</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    [NotifyPropertyChangedFor(nameof(IsLocalSignIn), nameof(LocalText), nameof(OtherWayLabel))]
    private bool _withPassword;
    /// <summary>Sign in works without a password: the card shows in the fields' place.</summary>
    public bool IsLocalSignIn => LocalAvailable && !WithPassword;
    public const string LocalTitle = "Sign in available";
    public const string LocalLine = "No password needed on this network.";
    /// <summary>The card's text for screen readers, empty while the fields show.</summary>
    public string LocalText => IsLocalSignIn ? $"{LocalTitle}. {LocalLine}" : "";
    public string OtherWayLabel => WithPassword ? "Sign in without a password" : "Use a username and password";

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

    /// <summary>The server in Server said it isn't set up: the button reads "Set up" and opens setup's first step.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SubmitLabel))] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    private bool _serverNeedsSetup;
    public string SubmitLabel => ServerNeedsSetup ? "Set up" : "Sign in";
    /// <summary>A line under the group in the secondary colour ("This server isn’t set up yet.").</summary>
    public const string SetUpElsewhere = "This server is set up. Sign in.";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNote))] private string? _note;
    public bool HasNote => !string.IsNullOrEmpty(Note);

    public bool CanSubmit => Server.Trim().Length > 0 && (ServerNeedsSetup || IsLocalSignIn || Username.Trim().Length > 0 && Password.Length > 0);

    partial void OnServerChanged(string value)
    {
        ServerProblem = PasswordProblem = false;
        Message = null;
        Note = null;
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
        WithPassword = false;
        ServerNeedsSetup = false;
        if (Note == CoralApi.NotSetUp) Note = null;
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
            var status = await CoralApi.Status(server, Handler, ct);
            if (ct.IsCancellationRequested || Volatile.Read(ref _asked) != version || shell.IsSignedIn) return;
            LocalAvailable = !status.RequiresSetup && status.LocalSignInAvailable;
            ServerNeedsSetup = status.RequiresSetup;
            if (status.RequiresSetup) Note = CoralApi.NotSetUp;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            // Unreachable or an error: Sign in needs a username and password, and Submit says what went wrong.
            Console.Error.WriteLine($"[Coral] ask about signing in: {(e is CoralApiException ? e.Message : e)}");
        }
    }

    partial void OnPasswordChanged(string value) => PasswordProblem = false;

    /// <summary>The user typed or pasted in Username or Password (the view says so). Text that code fills in doesn't count.</summary>
    internal void Typed() => WithPassword = true;

    /// <summary>
    /// The server refused to sign in without a password (it turned that off, or this address isn't trusted). The
    /// refusal stands until the address changes, so a running ask is dropped.
    /// </summary>
    internal void RefusedLocal()
    {
        _ask?.Cancel();
        Interlocked.Increment(ref _asked);
        LocalAvailable = false;
        PasswordProblem = true;
        Message = "Enter your username and password";
    }

    /// <summary>The button under Sign in: from the card to the fields, and back.</summary>
    [RelayCommand]
    private void OtherWay()
    {
        PasswordProblem = false;
        Message = null;
        WithPassword = !WithPassword;
    }

    [RelayCommand] private void TogglePassword() => ShowPassword = !ShowPassword;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private Task Submit() => Guard.Run(SignIn, "sign in", e => Message = Guard.DialogText(e));

    private async Task SignIn()
    {
        ServerProblem = PasswordProblem = false;
        Message = null;
        if (CoralApi.Normalize(Server) is not { } server)
        {
            ServerProblem = true;
            Message = "Can’t reach this server";
            return;
        }
        if (ServerNeedsSetup)
        {
            OpenSetup(server);
            return;
        }
        Note = null;
        var local = IsLocalSignIn;
        // Server can change while this runs: the answer is about the address it was sent to.
        var typed = Server.Trim();
        var asked = Volatile.Read(ref _asked);
        try
        {
            var login = local
                ? await CoralApi.LocalLogin(server, deviceId: null, Handler)
                : await CoralApi.Login(server, Username.Trim(), Password, deviceId: null, Handler);
            Password = "";
            var problem = await shell.SignedIn(server, typed, login, stillOpen: () => shell.ShowsSignIn);
            if (shell.ShowsSignIn) Message = problem;
        }
        catch (CoralApiException e) when (Volatile.Read(ref _asked) != asked)
        {
            Console.Error.WriteLine($"[Coral] sign in to {typed}, an address since changed: {e.Message}");
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            Guard.Log("sign in", e);
            ServerProblem = true;
            Message = "Can’t reach this server";
        }
        catch (CoralApiException e) when (local && e.Status is HttpStatusCode.Forbidden)
        {
            Console.Error.WriteLine($"[Coral] local sign in refused: {e.Message}");
            RefusedLocal();
        }
        catch (CoralApiException e) when (e.Status is HttpStatusCode.Unauthorized)
        {
            Console.Error.WriteLine($"[Coral] sign in: {e.Message}");
            PasswordProblem = true;
            Message = "Username or password is incorrect";
        }
        catch (CoralApiException e) when (e.NeedsSetup)
        {
            // Not a failure: the server is new.
            OpenSetup(server);
        }
    }

    /// <summary>Setup's first step, with the username and password typed here.</summary>
    private void OpenSetup(Uri server)
    {
        Note = null;
        shell.StartSetup(server, Server.Trim(), Username.Trim(), Password);
        Password = "";
    }

    /// <summary>Back from setup: someone else finished it, so the page asks to sign in, with the username kept.</summary>
    internal void SetUpByOthers(string username)
    {
        Username = username;
        Password = "";
        CheckLocal();
        Note = SetUpElsewhere;
    }

    /// <summary>"Use this computer" under Sign in: back to the first start's choice.</summary>
    [RelayCommand] private void UseThisComputer() => shell.Welcome = new WelcomeViewModel(shell);
}
