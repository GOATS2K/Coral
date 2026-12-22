using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Coral.Desktop.ViewModels;

/// <summary>Why the built-in server can't open the library on this computer.</summary>
public enum LocalProblem
{
    None,
    /// <summary>Another Coral has the data folder, and it can't be reached (another built-in server).</summary>
    InUse,
    /// <summary>The built-in server failed to start.</summary>
    StartFailed,
}

/// <summary>
/// First start: "Use this computer" or "Connect to a server", on the sign-in page's ground. While the built-in server
/// starts, the first row shows a spinner. When it can't open the library, a problem takes the rows' place.
/// Design only: the commands are wired after approval.
/// </summary>
public sealed partial class WelcomeViewModel(ShellViewModel shell) : ObservableObject
{
    public ShellViewModel Shell { get; } = shell;

    /// <summary>"Use this computer" was picked: the built-in server is starting.</summary>
    [ObservableProperty] private bool _starting;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Choosing), nameof(IsInUse), nameof(IsStartFailed), nameof(ProblemTitle), nameof(ProblemLine))]
    private LocalProblem _problem;

    public bool Choosing => Problem == LocalProblem.None;
    public bool IsInUse => Problem == LocalProblem.InUse;
    public bool IsStartFailed => Problem == LocalProblem.StartFailed;

    public string ProblemTitle => Problem switch
    {
        LocalProblem.InUse => "Coral is already open",
        LocalProblem.StartFailed => "Coral can’t start",
        _ => "",
    };

    public string ProblemLine => Problem switch
    {
        LocalProblem.InUse => "Another Coral is using the music library on this computer. Close it and try again.",
        LocalProblem.StartFailed => "Coral can’t open the music library on this computer. The log has the details.",
        _ => "",
    };

    [RelayCommand] private void UseThisComputer() { }

    [RelayCommand] private void ConnectToServer() => Shell.Welcome = null;

    [RelayCommand] private Task TryAgain() => Task.CompletedTask;

    [RelayCommand] private void ShowLog() => Services.FileReveal.Show(Services.LogFile.CurrentPath);
}
