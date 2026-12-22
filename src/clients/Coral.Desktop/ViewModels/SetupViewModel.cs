using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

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
/// the form's place, and what the user typed stays (the password is cleared).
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

    private bool CanContinue() => Username.Trim().Length > 0 && Password.Length > 0;
    private bool CanAdd() => !string.IsNullOrWhiteSpace(NewPath);

    [RelayCommand] private void TogglePassword() => ShowPassword = !ShowPassword;

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private Task Continue() => Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private Task Add() => Task.CompletedTask;

    /// <summary>The folder from the system's folder picker (a server on this computer).</summary>
    public Task AddPicked(string path) => Task.CompletedTask;

    [RelayCommand]
    private void Done()
    {
    }

    [RelayCommand]
    private void ChangeServer()
    {
    }

    [RelayCommand]
    private Task TryAgain() => Task.CompletedTask;
}
