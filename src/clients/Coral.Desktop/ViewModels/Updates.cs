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

/// <summary>A part of the release notes: "Features" or "Bug fixes", and its lines.</summary>
public sealed record NoteSection(string Title, IReadOnlyList<string> Items);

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
    /// What is new, as plain text. Hand-written notes (docs/releases/&lt;tag&gt;.md) give the list items under their
    /// headings "Features" and "Bug fixes" (or "What's new"), generated notes all their items. At most 8 each.
    /// An item for one system starts with its name ("**Windows:** Added …"): the others don't show it, and it shows
    /// without the name. With no system, all items show as they are.
    /// </summary>
    public static IReadOnlyList<NoteSection> Notes(string markdown, string? system = null)
    {
        var sections = new List<NoteSection>();
        List<string>? items = null;
        foreach (var line in markdown.Replace("\r", "").Split('\n').Select(l => l.Trim()))
        {
            if (line.StartsWith('#'))
            {
                items = ReleaseNotes.Section().IsMatch(line) ? [] : null;
                if (items is not null) sections.Add(new NoteSection(line.TrimStart('#').Trim().Replace('\'', '’'), items));
            }
            else if (items is not null) AddItem(items, line, system);
        }
        if (sections.Count > 0) return sections.Where(s => s.Items.Count > 0).ToList();

        var all = new List<string>();
        foreach (var line in markdown.Replace("\r", "").Split('\n')) AddItem(all, line.Trim(), system);
        return all.Count > 0 ? [new NoteSection("What’s new", all)] : [];
    }

    /// <summary>This computer's system, as the release notes name it.</summary>
    public static string ThisSystem { get; } = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "Mac" : "Linux";

    /// <summary>
    /// A list item without links, bold, code and GitHub's "by @x in …". Other lines are left out, and so are the items
    /// of another system.
    /// </summary>
    private static void AddItem(List<string> items, string line, string? system)
    {
        if (items.Count == 8 || !(line.StartsWith("* ", StringComparison.Ordinal) || line.StartsWith("- ", StringComparison.Ordinal))) return;
        var text = ReleaseNotes.Link().Replace(line[2..], "$1").Replace("**", "").Replace("__", "").Replace("`", "");
        text = ReleaseNotes.Emphasis().Replace(text, "$1");
        text = ReleaseNotes.ByIn().Replace(text, "");
        text = ReleaseNotes.In().Replace(text, "").Trim();
        if (system is not null && ReleaseNotes.System().Match(text) is { Success: true } label)
        {
            if (label.Groups[1].Value != system) return;
            text = text[label.Length..];
        }
        if (text.Length > 0) items.Add(text);
    }

    public static bool IsError(UpdateState state) => state is UpdateState.CheckFailed or UpdateState.DownloadStopped
        or UpdateState.Damaged or UpdateState.NoSpace or UpdateState.NotInstalled;
}

/// <summary>
/// Settings › Updates and the bubble on the user's initial circle. Services/UpdateController.cs sets the fields on the
/// UI thread and runs the pill (docs/plans/438-the-desktop-app-checks-for-updates-when.md).
/// </summary>
public sealed partial class UpdatesViewModel : ObservableObject
{
    /// <summary>This app's version ("0.2.0").</summary>
    [ObservableProperty] private string _current = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(PillLabel), nameof(HasPill), nameof(IsError), nameof(IsChecking),
        nameof(IsDownloading), nameof(IsUpToDate), nameof(IsReady), nameof(HasNotes), nameof(HasNotice), nameof(SettingsTip), nameof(SettingsName))]
    private UpdateState _state;

    /// <summary>The newest release ("0.3.0"), when there is one.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title))] private string? _next;

    /// <summary>The line under the title; empty for none.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasLine))] private string _line = "";

    /// <summary>What is new in the release, by section (<see cref="UpdateText.Notes"/>).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotes))] private IReadOnlyList<NoteSection> _notes = [];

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

    /// <summary>The server on another machine has an update, and this user can install it (ServerUpdate.cs).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotice), nameof(SettingsTip), nameof(SettingsName))] private bool _serverHasUpdate;

    /// <summary>The tooltip of the rail's initial circle, which opens Settings.</summary>
    public string SettingsTip => HasNotice ? "Update available" : "Settings";

    /// <summary>The rail's initial circle for screen readers.</summary>
    public string SettingsName => HasNotice ? "Settings, update available" : "Settings";

    /// <summary>The bubble on the user's initial circle: an update for this app or for the server.</summary>
    public bool HasNotice => ServerHasUpdate || State is UpdateState.Available or UpdateState.Downloading or UpdateState.Ready
        or UpdateState.DownloadStopped or UpdateState.Damaged or UpdateState.NoSpace or UpdateState.NotInstalled
        or UpdateState.NeedsNewerServer or UpdateState.CantUpdateHere;
}
