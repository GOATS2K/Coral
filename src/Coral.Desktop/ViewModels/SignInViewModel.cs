using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

/// <summary>Round W2 desktop sign-in: Server, Username, Password; the button stays disabled until all three are filled.</summary>
public sealed partial class SignInViewModel(ShellViewModel shell) : ObservableObject
{
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _server = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _username = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SubmitCommand))] private string _password = "";
    [ObservableProperty] private bool _showPassword;

    /// <summary>Ring and warning on Server.</summary>
    [ObservableProperty] private bool _serverProblem;
    /// <summary>Ring and warning on Password.</summary>
    [ObservableProperty] private bool _passwordProblem;
    /// <summary>The line under the group.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasMessage))] private string? _message;
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    public bool CanSubmit => Server.Trim().Length > 0 && Username.Trim().Length > 0 && Password.Length > 0;

    partial void OnServerChanged(string value) => ServerProblem = false;
    partial void OnPasswordChanged(string value) => PasswordProblem = false;

    [RelayCommand] private void TogglePassword() => ShowPassword = !ShowPassword;

    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private async Task Submit()
    {
        ServerProblem = PasswordProblem = false;
        Message = null;
        if (CoralApi.Normalize(Server) is not { } server)
        {
            ServerProblem = true;
            Message = "Can’t reach this server";
            return;
        }
        try
        {
            var login = await CoralApi.Login(server, Username.Trim(), Password, deviceId: null);
            Password = "";
            shell.SignedIn(server, Server.Trim(), login);
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            ServerProblem = true;
            Message = "Can’t reach this server";
        }
        catch (CoralApiException e) when (e.Status is HttpStatusCode.Unauthorized)
        {
            PasswordProblem = true;
            Message = "Username or password is incorrect";
        }
        catch (CoralApiException e) when (e.NeedsSetup)
        {
            // QA: say where the web UI is (the server's own address).
            Message = $"This server hasn’t been set up yet. Open {server.ToString().TrimEnd('/')} in a browser to finish setting it up.";
        }
        catch (CoralApiException e)
        {
            Message = e.Message;
        }
    }
}
