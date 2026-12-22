using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Services;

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

    /// <summary>The line under the title.</summary>
    public static string Line(UpdateState state, DateTimeOffset? checkedAt, DateTimeOffset now, UpdateRelease? release, string? next,
        UpdatePlace place) => state switch
    {
        UpdateState.Idle => LastChecked(checkedAt, now),
        UpdateState.Checking => "Checking for updates…",
        UpdateState.UpToDate => "Coral is up to date.",
        UpdateState.Available => release is { Size: > 0 } r ? $"{GpuText.Bytes(r.Size)} to download." : "",
        UpdateState.Downloading => release is { } r ? Downloading(0, r.Size) : "",
        UpdateState.Ready => "Restart Coral to finish the update.",
        UpdateState.CheckFailed => "Couldn’t check for updates.",
        UpdateState.DownloadStopped => "The download stopped. Try again.",
        UpdateState.Damaged => "The files were damaged. Try again.",
        UpdateState.NoSpace => "This computer is out of space.",
        UpdateState.NotInstalled => "The update didn’t install. Try again.",
        UpdateState.CantUpdateHere => place == UpdatePlace.Translocated
            ? "Move Coral to Applications, then open it again."
            : "Coral can’t update itself in this folder.",
        UpdateState.NeedsNewerServer => Coral.Configuration.CoralVersion.TryParse(next, out var v) ? $"Update your server to {v.Major}.{v.Minor} first." : "",
        UpdateState.Off => "This copy of Coral doesn’t update itself.",
        _ => "",
    };

    /// <summary>"Last checked today at 09:12.", "Last checked 21 Dec.", or nothing when never checked.</summary>
    public static string LastChecked(DateTimeOffset? checkedAt, DateTimeOffset now)
    {
        if (checkedAt is not { } c) return "";
        var local = c.ToOffset(now.Offset);
        return local.Date == now.Date
            ? $"Last checked today at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}."
            : $"Last checked {local.ToString("d MMM", CultureInfo.InvariantCulture)}.";
    }

    /// <summary>"41% · 46 MB of 112 MB"</summary>
    public static string Downloading(int percent, long size) =>
        $"{percent}% · {GpuText.Bytes(size * percent / 100)} of {GpuText.Bytes(size)}";

    /// <summary>
    /// What is new: the release notes' list items as plain text (links, bold, code and GitHub's "by @x in …" taken
    /// out), at most 8. Hand-written notes (docs/releases/&lt;tag&gt;.md) give only the items under their "What's new"
    /// heading; generated notes give all their items.
    /// </summary>
    public static IReadOnlyList<string> Notes(string markdown)
    {
        var lines = markdown.Replace("\r", "").Split('\n');
        var start = Array.FindIndex(lines, l => ReleaseNotes.WhatsNew().IsMatch(l.Trim()));
        var items = new List<string>();
        for (var i = start >= 0 ? start + 1 : 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (start >= 0 && line.StartsWith('#')) break; // the next section
            if (!(line.StartsWith("* ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal))) continue;
            var text = ReleaseNotes.Link().Replace(line[2..], "$1").Replace("**", "").Replace("__", "").Replace("`", "");
            text = ReleaseNotes.Emphasis().Replace(text, "$1");
            text = ReleaseNotes.ByIn().Replace(text, "");
            text = ReleaseNotes.In().Replace(text, "").Trim();
            if (text.Length > 0) items.Add(text);
            if (items.Count == 8) break;
        }
        return items;
    }

    public static bool IsError(UpdateState state) => state is UpdateState.CheckFailed or UpdateState.DownloadStopped
        or UpdateState.Damaged or UpdateState.NoSpace or UpdateState.NotInstalled;
}

/// <summary>
/// Settings › Updates and the quiet notice on the Settings gear. Services/UpdateController.cs sets the fields on the
/// UI thread and runs the pill (docs/plans/438-the-desktop-app-checks-for-updates-when.md).
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    /// <summary>This app's version ("0.2.0").</summary>
    [ObservableProperty] private string _current = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(PillLabel), nameof(HasPill), nameof(IsError), nameof(IsChecking),
        nameof(IsDownloading), nameof(IsUpToDate), nameof(IsReady), nameof(HasNotes), nameof(HasNotice), nameof(SettingsName))]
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

    /// <summary>What the pill does (Services/UpdateController.cs); null while nothing runs updates (tests, designs).</summary>
    public Action? Act { get; set; }

    [RelayCommand] private void Pill() => Act?.Invoke();

    /// <summary>The Settings gear's accessible name: it says when there is an update.</summary>
    public string SettingsName => HasNotice ? "Settings, update available" : "Settings";

    /// <summary>The quiet notice: a dot on the Settings gear (and the tablet rail's initial circle).</summary>
    public bool HasNotice => State is UpdateState.Available or UpdateState.Ready or UpdateState.NeedsNewerServer
        or UpdateState.CantUpdateHere;
}
