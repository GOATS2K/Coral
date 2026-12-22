using CommunityToolkit.Mvvm.ComponentModel;

namespace Coral.Desktop.ViewModels;

/// <summary>What the Settings › Updates card shows (task 438).</summary>
public enum UpdateState
{
    /// <summary>Not checked since Coral started, or checked earlier with no answer to show.</summary>
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    /// <summary>Downloaded and checked: a restart installs it.</summary>
    Ready,
    CheckFailed,
    DownloadStopped,
    Damaged,
    NoSpace,
    /// <summary>The update ran and Coral is still the old version.</summary>
    NotInstalled,
    /// <summary>Coral can't write where it is installed (a read-only folder, an AppImage owned by root).</summary>
    CantUpdateHere,
    /// <summary>The new app needs a newer standalone server than the one it is connected to.</summary>
    NeedsNewerServer,
    /// <summary>A debug build, a checkout or a try copy: it never updates itself.</summary>
    Off,
}

/// <summary>The card's copy, by state (the copy rule: short sentences, common words).</summary>
public static class UpdateText
{
    public const string Header = "Updates";

    public static string Title(UpdateState state, string current, string? next) => state switch
    {
        UpdateState.Available or UpdateState.DownloadStopped or UpdateState.Damaged or UpdateState.NoSpace
            or UpdateState.NotInstalled or UpdateState.CantUpdateHere or UpdateState.NeedsNewerServer => $"Coral {next} is available",
        UpdateState.Downloading => $"Downloading Coral {next}",
        UpdateState.Ready => $"Coral {next} is ready",
        _ => $"Coral {current}",
    };

    public static string? Pill(UpdateState state) => state switch
    {
        UpdateState.Idle or UpdateState.UpToDate => "Check now",
        UpdateState.Available => "Download",
        UpdateState.Downloading => "Cancel",
        UpdateState.Ready => "Restart",
        UpdateState.CheckFailed or UpdateState.DownloadStopped or UpdateState.Damaged or UpdateState.NoSpace
            or UpdateState.NotInstalled => "Try again",
        UpdateState.CantUpdateHere => "Open release",
        _ => null,
    };

    public static bool IsError(UpdateState state) => state is UpdateState.CheckFailed or UpdateState.DownloadStopped
        or UpdateState.Damaged or UpdateState.NoSpace or UpdateState.NotInstalled;
}

/// <summary>
/// Settings › Updates and the quiet notice on the Settings gear. The design only: the fields are set from outside;
/// checking, downloading and installing come with the build (docs/plans/438-the-desktop-app-checks-for-updates-when.md).
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    /// <summary>This app's version ("0.2.0").</summary>
    [ObservableProperty] private string _current = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(PillLabel), nameof(HasPill), nameof(IsError), nameof(IsChecking),
        nameof(IsDownloading), nameof(IsUpToDate), nameof(IsReady), nameof(HasNotes), nameof(HasNotice))]
    private UpdateState _state;

    /// <summary>The newest release ("0.3.0"), when there is one.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title))] private string? _next;

    /// <summary>The line under the title; empty for none.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLine))] private string _line = "";

    /// <summary>What is new in the release, one line per item (the release notes' list).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotes))] private IReadOnlyList<string> _notes = [];

    /// <summary>0 to 1 while downloading.</summary>
    [ObservableProperty] private double _fraction;

    public string Title => UpdateText.Title(State, Current, Next);
    public string? PillLabel => UpdateText.Pill(State);
    public bool HasPill => PillLabel is not null;
    public bool HasLine => Line.Length > 0;
    public bool IsError => UpdateText.IsError(State);
    public bool IsChecking => State == UpdateState.Checking;
    public bool IsDownloading => State == UpdateState.Downloading;
    public bool IsUpToDate => State == UpdateState.UpToDate;
    public bool IsReady => State == UpdateState.Ready;
    public bool HasNotes => Notes.Count > 0 && State is UpdateState.Available or UpdateState.NeedsNewerServer or UpdateState.CantUpdateHere;

    /// <summary>The quiet notice: a dot on the Settings gear (and the tablet rail's initial circle).</summary>
    public bool HasNotice => State is UpdateState.Available or UpdateState.Ready or UpdateState.NeedsNewerServer
        or UpdateState.CantUpdateHere;
}
