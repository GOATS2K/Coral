using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Settings: a 640px column of cards. Account (76px row, "host · role") and Sessions; Server (admins only): Music
/// folders and Sound analysis; App: Appearance (Match system / Light / Dark) and Streaming quality; Sign out.
/// </summary>
/// <remarks>
/// The page never waits for the server: it shows at once, and what belongs to this app works without one. The rows
/// that need the server load behind it (<see cref="PageViewModel.Extras"/>). While the server can't be reached they
/// stay in place, disabled at .4, and they load again when it answers.
/// </remarks>
public sealed partial class SettingsPageViewModel : PageViewModel
{
    public SettingsPageViewModel(ShellViewModel shell) : base(shell)
    {
        Username = shell.Username;
        IsAdmin = shell.IsAdmin;
        HasArtistNames = shell.IsAdmin;
        AccountLine = Host;
        _openedOn = shell.Api;
        shell.PropertyChanged += (_, e) =>
        {
            // A page of a library that was closed (switched or signed out) loads nothing more.
            if (e.PropertyName != nameof(ShellViewModel.Offline) || Shell.Api != _openedOn) return;
            OnPropertyChanged(nameof(ServerRowsEnabled));
            // The server answers again: the rows that need it load again and light up.
            if (!Shell.Offline && ServerRows != ServerRowsState.Loaded && Shell.Api is not null) Extras = LoadFromServer();
        };
    }

    /// <summary>The library this page was opened on.</summary>
    private readonly ICoralApi? _openedOn;

    public override string Heading => "Settings";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    /// <summary>Opened from the "Can’t reach …" card: the Library row gets the keyboard focus.</summary>
    public bool FocusLibrary { get; init; }

    [ObservableProperty] private string _username = "";
    [ObservableProperty] private string _accountLine = "";
    [ObservableProperty] private bool _isAdmin;

    /// <summary>The rows that need the server: loading, loaded, or the server didn't give them.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ServerRowsEnabled))] private ServerRowsState _serverRows;

    /// <summary>Account, Sessions and the Server card: disabled (.4) while the server can't give them.</summary>
    public bool ServerRowsEnabled => ServerRows != ServerRowsState.Unavailable && !Shell.Offline;

    /// <summary>The account line's host: "This computer", or the server's host and port.</summary>
    private string Host => Shell.UsesThisComputer ? "This computer" : Shell.Api?.Base.Authority ?? "";
    [ObservableProperty] private string _sessions = "";
    [ObservableProperty] private string _folders = "";
    [ObservableProperty] private string _analysis = "";
    /// <summary>The number of suggestions; the row hides when there are none and nothing is done (or the server has no merges).</summary>
    [ObservableProperty] private string _artistNames = "";
    [ObservableProperty] private bool _hasArtistNames;

    public string Initial => Username.Length > 0 ? Username[..1].ToUpperInvariant() : "";

    /// <summary>About: this app's version, short commit and commit date ("0.2.0 · 4e4eeea · 16 Dec 2026").</summary>
    public string AppVersion { get; } = BuildInfo.Of(typeof(SettingsPageViewModel).Assembly).ToString();

    /// <summary>About: the server's version; empty while it loads, else Offline, Older version or Unknown when it can't be read.</summary>
    [ObservableProperty] private string _serverVersion = "";

    /// <summary>About: the line under the card when the newest release is newer than the server; empty otherwise.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasServerUpdate), nameof(ShowServerUpdate))] private string _serverUpdate = "";

    public bool HasServerUpdate => ServerUpdate.Length > 0;

    /// <summary>
    /// The server's update line. With the built-in server it is the app's own update, which the Updates card shows:
    /// one notice (the built-in server doesn't check, so its latest is null anyway).
    /// </summary>
    public bool ShowServerUpdate => HasServerUpdate && !Shell.OnThisComputer;

    /// <summary>Settings › Updates: this app's own updates.</summary>
    public UpdatesViewModel Updates => Shell.Updates;

    public string Quality => Shell.Prefs.Bitrate is { } br ? $"{br} kbps" : "Original";

    /// <summary>Library: "This computer", or the server's host and port.</summary>
    public string Library => Shell.UsesThisComputer ? "This computer" : Api.Base.Authority;
    public string LibraryIcon => Shell.UsesThisComputer ? Theme.Icons.DeviceComputer : Theme.Icons.Server;

    /// <summary>Library's menu: where the music comes from, with a checkmark column. Switching deletes nothing.</summary>
    public IReadOnlyList<MenuEntry> LibraryMenu() =>
    [
        new("This computer", null, () => { if (!Shell.UsesThisComputer) Shell.SwitchToThisComputer().Forget(); }) { Checked = Shell.UsesThisComputer },
        new("A Coral server", null, () => { if (Shell.UsesThisComputer) Shell.SwitchToServer().Forget(); }) { Checked = !Shell.UsesThisComputer },
    ];

    public Appearance Appearance
    {
        get => Shell.Prefs.Appearance;
        set
        {
            Shell.SetAppearance(value);
            OnPropertyChanged();
        }
    }

    [RelayCommand] private void SetAppearance(Appearance a) => Appearance = a;

    protected override Task Load()
    {
        Extras = LoadFromServer();
        return Task.CompletedTask;
    }

    /// <summary>The last start of <see cref="LoadFromServer"/>: an older one that ends later changes nothing.</summary>
    private int _serverLoad;

    /// <summary>The rows that need the server, and the About group's Server row. Never throws.</summary>
    private async Task LoadFromServer()
    {
        var load = ++_serverLoad;
        ServerRows = ServerRowsState.Loading;
        var version = LoadServerVersion();
        try
        {
            await LoadAccount();
            if (load == _serverLoad) ServerRows = ServerRowsState.Loaded;
        }
        catch (Exception e)
        {
            Guard.Log("settings", e);
            if (load != _serverLoad) return;
            ServerRows = ServerRowsState.Unavailable;
            // Only the library in use goes offline: a closed one failing late says nothing about the new one.
            if (e is CoralApiException { Unreachable: true } && Shell.Api == _openedOn) Shell.GoOffline();
        }
        finally
        {
            await version;
        }
    }

    /// <summary>The About group's Server row. A failure shows in the row and never fails the page.</summary>
    private async Task LoadServerVersion()
    {
        // A reload (Try again) shows no update line while it loads or when it fails.
        ServerUpdate = "";
        try
        {
            var v = await Api.ServerVersion();
            ServerVersion = BuildInfo.Text(v.Version, v.Commit, v.Date);
            ServerUpdate = UpdateVersion(v) is { } latest ? $"Server update available: {latest}" : "";
        }
        catch (Exception e)
        {
            Guard.Log("server version", e);
            ServerVersion = ServerVersionError(e);
            ServerUpdate = "";
        }
    }

    /// <summary>The newest release when it is newer than the server; null when either can't be read or it isn't newer.</summary>
    internal static string? UpdateVersion(ServerVersionDto v) =>
        CoralVersion.TryParse(v.Latest, out var latest) && CoralVersion.TryParse(v.Version, out var server)
        && latest.IsNewerThan(server) ? v.Latest!.Trim() : null;

    internal static string ServerVersionError(Exception e) => e switch
    {
        CoralApiException { Unreachable: true } => "Offline",
        CoralApiException { Status: System.Net.HttpStatusCode.NotFound } => "Older version",
        _ => "Unknown",
    };

    private async Task LoadAccount()
    {
        var me = await Api.Me();
        Username = me.Username;
        AccountLine = $"{Host} · {ShellViewModel.RoleName(me.Role)}";
        IsAdmin = me.Role == UserRole.Admin;
        var devices = Api.Devices();
        if (IsAdmin)
        {
            var folders = Api.MusicFolders();
            var analysis = Api.SoundAnalysis();
            await Task.WhenAll(devices, folders, analysis);
            Folders = (await folders).Count.ToString("N0");
            Analysis = $"{(await analysis).MaxConcurrentInstances} at once";
            // Manage artists is always there for admins; the value is the number of suggestions, if any.
            HasArtistNames = true;
            try
            {
                var names = await Api.ArtistNames();
                ArtistNames = names.Suggestions > 0 ? names.Suggestions.ToString("N0") : "";
            }
            catch (CoralApiException e) when (!e.Unreachable)
            {
                Console.Error.WriteLine($"[Coral] artist names: {e.Message}");
                ArtistNames = "";
            }
        }
        Sessions = (await devices).Count(d => d.HasActiveSession).ToString("N0");
    }

    /// <summary>Streaming quality: the menu with a checkmark column.</summary>
    public IReadOnlyList<MenuEntry> QualityMenu() =>
        new int?[] { null, 320, 256, 192, 128 }.Select(br => new MenuEntry(br is { } b ? $"{b} kbps" : "Original", null, () =>
        {
            Shell.SetBitrate(br);
            OnPropertyChanged(nameof(Quality));
        }) { Checked = br == Shell.Prefs.Bitrate }).ToList();

    /// <summary>Now playing, Time: the menu with a checkmark column; each item has its example on the right.</summary>
    public IReadOnlyList<MenuEntry> SeekBarTimeMenu() =>
    [
        new("Remaining", null, () => Shell.NowPlaying.SeekBarTime = SeekBarTime.Remaining)
            { Checked = Shell.NowPlaying.SeekBarTime == SeekBarTime.Remaining, Detail = "-3:36" },
        new("Total", null, () => Shell.NowPlaying.SeekBarTime = SeekBarTime.Total)
            { Checked = Shell.NowPlaying.SeekBarTime == SeekBarTime.Total, Detail = "5:08" },
    ];

    /// <summary>Key notation: the menu with a checkmark column; each item has its example on the right.</summary>
    public IReadOnlyList<MenuEntry> NotationMenu() =>
        MusicalKey.Notations.Select(n => new MenuEntry(MusicalKey.NotationName(n.Notation), null,
            () => Shell.TrackInfo.Notation = n.Notation) { Checked = n.Notation == Shell.TrackInfo.Notation, Detail = n.Example }).ToList();

    [RelayCommand] private void OpenAccount() => Shell.Navigate(new AccountPageViewModel(Shell));
    [RelayCommand] private void OpenSessions() => Shell.Navigate(new SessionsPageViewModel(Shell));
    [RelayCommand] private void OpenFolders() => Shell.Navigate(new MusicFoldersPageViewModel(Shell));
    [RelayCommand] private void OpenAnalysis() => Shell.Navigate(new SoundAnalysisPageViewModel(Shell));
    [RelayCommand] private void OpenArtistNames() => Shell.Navigate(new ArtistNamesPageViewModel(Shell));

    /// <summary>Hidden from recommendations; offline the row is greyed and shows why.</summary>
    [RelayCommand]
    private void OpenHiddenTracks()
    {
        if (Shell.Offline) Shell.ShowOfflineRecommendations();
        else Shell.Navigate(new HiddenTracksPageViewModel(Shell));
    }

    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(Initial));
}

/// <summary>Settings' rows that need the server: still loading, loaded, or the server didn't give them.</summary>
public enum ServerRowsState { Loading, Loaded, Unavailable }

/// <summary>Account: 88px initial, name 22/700 and role; a Username / Role card; Change password.</summary>
public sealed partial class AccountPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Account";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    [ObservableProperty] private string _username = shell.Username;
    [ObservableProperty] private string _role = "";

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ChangePasswordCommand))] [NotifyPropertyChangedFor(nameof(Mismatch), nameof(Footer), nameof(FooterIsError))]
    private string _current = "";

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ChangePasswordCommand))] [NotifyPropertyChangedFor(nameof(Mismatch), nameof(Footer), nameof(FooterIsError))]
    private string _new = "";

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ChangePasswordCommand))] [NotifyPropertyChangedFor(nameof(Mismatch), nameof(Footer), nameof(FooterIsError))]
    private string _repeat = "";

    /// <summary>The server's answer to the last attempt, if it failed.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Footer), nameof(FooterIsError))] private string? _error;

    public bool Mismatch => Repeat.Length > 0 && New != Repeat;

    /// <summary>Under the card (iOS copy): the mismatch, the server's answer, or what happens to other sessions.</summary>
    public string Footer => Mismatch ? "The new passwords don’t match." : Error ?? "Your other sessions stay signed in.";
    public bool FooterIsError => Mismatch || Error is not null;

    public string Initial => Username.Length > 0 ? Username[..1].ToUpperInvariant() : "";

    protected override async Task Load()
    {
        var me = await Api.Me();
        Username = me.Username;
        Role = ShellViewModel.RoleName(me.Role);
        HasPassword = me.HasPassword;
    }

    /// <summary>The owner of the library on this computer has no password: the page shows no Change password card.</summary>
    [ObservableProperty] private bool _hasPassword = true;

    private bool CanChange() => Current.Length > 0 && New.Length > 0 && New == Repeat;

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task ChangePassword()
    {
        Error = null;
        await Guard.Run(async () =>
        {
            await Api.ChangePassword(Current, New);
            Current = New = Repeat = "";
            Shell.ShowToast(new ToastViewModel(null, "Password changed", null));
        }, "change the password", e =>
        {
            Error = e is CoralApiException { Unauthorized: true } ? "The current password is wrong." : Guard.DialogText(e);
            if (e is CoralApiException { Unreachable: true }) Shell.GoOffline();
        });
    }

    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(Initial));
}

/// <summary>A session row: the device, "kind · last seen", and Sign out for other sessions.</summary>
public sealed partial class SessionRow(DeviceDto device, Func<SessionRow, Task> signOut)
{
    public DeviceDto Device { get; } = device;
    public string Name => Device.Name;
    public string Line => $"{SessionsPageViewModel.Kind(Device)} · {(Device.IsCurrent ? "Active now" : SessionsPageViewModel.Ago(Device.LastSeenAt, DateTimeOffset.Now))}";

    [RelayCommand]
    private Task SignOut() => signOut(this);
}

/// <summary>Sessions: "This computer", then "Other sessions" with Sign out each and "Sign out all other sessions".</summary>
public sealed partial class SessionsPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Sessions";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    [ObservableProperty] private SessionRow? _current;
    public ObservableCollection<SessionRow> Others { get; } = [];
    [ObservableProperty] private bool _hasOthers;

    protected override async Task Load()
    {
        var devices = await Api.Devices();
        Current = devices.FirstOrDefault(d => d.IsCurrent) is { } me ? new SessionRow(me, _ => Task.CompletedTask) : null;
        Others.Clear();
        foreach (var d in devices.Where(d => !d.IsCurrent && d.HasActiveSession).OrderByDescending(d => d.LastSeenAt))
            Others.Add(new SessionRow(d, SignOutOne));
        HasOthers = Others.Count > 0;
    }

    /// <summary>The This computer row's Rename pill.</summary>
    [RelayCommand]
    private void Rename()
    {
        if (Current is not { } me) return;
        Shell.Modal = new RenameDeviceDialog(me.Name, async name =>
        {
            await Api.RenameDevice(me.Device.Id, name);
            Shell.Modal = null;
            await Load();
        });
    }

    private async Task SignOutOne(SessionRow row) => await Shell.Guarded(async () =>
    {
        await Api.SignOutDevice(row.Device.Id);
        Others.Remove(row);
        HasOthers = Others.Count > 0;
    });

    [RelayCommand]
    private async Task SignOutOthers() => await Shell.Guarded(async () =>
    {
        await Api.SignOutOtherDevices();
        Others.Clear();
        HasOthers = false;
    });

    /// <summary>Device kinds: Web for browsers, the platform for phone apps, Desktop for computer apps.</summary>
    public static string Kind(DeviceDto d) => d switch
    {
        { Type: DeviceType.Web } => "Web",
        { Os: DeviceOs.iOS } => "iOS",
        { Os: DeviceOs.Android } => "Android",
        _ => "Desktop",
    };

    /// <summary>"Active now", "5 minutes ago", "2 hours ago", "Yesterday", "12 days ago", "3 weeks ago", "2 months ago".</summary>
    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var s = Math.Max(0, (now - when).TotalSeconds);
        static string N(double n, string unit) => ModelExtensions.Count((int)n, unit) + " ago";
        return s switch
        {
            < 120 => "Active now",
            < 3600 => N(s / 60, "minute"),
            < 86_400 => N(s / 3600, "hour"),
            < 172_800 => "Yesterday",
            < 86_400 * 14 => N(s / 86_400, "day"),
            < 86_400 * 60 => N(s / (86_400 * 7), "week"),
            _ => s / (86_400 * 30) < 24 ? N(s / (86_400 * 30), "month") : N(s / (86_400 * 365), "year"),
        };
    }
}

/// <summary>What a folder's scan shows, from api/music-folders. Newer servers also list a scan that waits or lists files.</summary>
internal static class FolderScans
{
    /// <summary>The scan the row shows: counted and reading (Scan), else waiting or listing (PendingScan).</summary>
    public static ScanJobProgress? Shown(MusicFolderDto f) => (f.Scan ?? f.PendingScan) is { CompletedAt: null } s ? s : null;

    /// <summary>A scan runs or waits, also for the GPU answer: the folders are read again until it is done.</summary>
    public static bool Busy(MusicFolderDto f) => Shown(f) is not null || f.ScanHeld == true;

    /// <summary>
    /// A server older than the waiting scans (no scanHeld in the add's answer) lists a scan only once its files are
    /// counted: after an add, its folders are read again for this long, so the row leaves "0 tracks".
    /// </summary>
    public static TimeSpan OlderServerWait { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Until when the folders are read again after <paramref name="added"/>: now, or later for an older server.</summary>
    public static DateTime ReadUntil(MusicFolderDto added) => DateTime.UtcNow + (added.ScanHeld is null ? OlderServerWait : TimeSpan.Zero);

    /// <summary>
    /// "1,234 tracks", "Waiting to scan", "Scanning", "Scanning · 12,400 files found" or "Scanning · 3,240 of 8,300".
    /// A server without phases gives "Scanning" until the files are counted.
    /// </summary>
    public static string Detail(MusicFolderDto f) => Shown(f) switch
    {
        null when f.ScanHeld == true => "Waiting to scan",
        null => ModelExtensions.Count(f.TrackCount, "track"),
        { Phase: ScanPhase.Waiting } => "Waiting to scan",
        { Phase: ScanPhase.Listing, FilesFound: > 0 and var found } => $"Scanning · {found:N0} files found",
        { Phase: ScanPhase.Listing } or { ExpectedTracks: 0 } => "Scanning",
        var scan => $"Scanning · {scan.TracksAdded + scan.TracksUpdated:N0} of {scan.ExpectedTracks:N0}",
    };
}

/// <summary>A music folder row: path, then its track count or its scan (<see cref="FolderScans.Detail"/>).</summary>
/// <param name="Missing">On this computer, the folder can't be found: the detail reads "Can’t find this folder" in the error colour.</param>
public sealed record FolderRow(string Path, string Detail, bool Missing = false);

/// <summary>Music folders: the folders, the add row (/path/to/music and Add), and "Scan all folders now".</summary>
public sealed partial class MusicFoldersPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Music folders";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    public ObservableCollection<FolderRow> Folders { get; } = [];

    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(AddCommand))] private string _newPath = "";
    [ObservableProperty] private string? _message;
    private bool _watching;
    private DateTime _readUntil;

    /// <summary>How often the rows are read while a scan runs; tests make it shorter.</summary>
    internal static TimeSpan WatchEvery { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The new-folder field's placeholder follows the server's OS (the neutral one until it answers).</summary>
    [ObservableProperty] private string _folderPlaceholder = PlaceholderFor(null);

    /// <summary>The library is on this computer: the add row offers the system's folder picker, as setup does.</summary>
    public bool CanPickFolder => Shell.UsesThisComputer;

    /// <summary>
    /// A path in the server OS's own form; the neutral one when the OS isn't known. On the user's own Linux computer
    /// (<paramref name="here"/>) it is their music folder, not a server's.
    /// </summary>
    internal static string PlaceholderFor(DeviceOs? os, bool here = false) => os switch
    {
        DeviceOs.Linux when here => "~/Music",
        DeviceOs.Windows => @"C:\Music",
        DeviceOs.MacOS => "/Users/you/Music",
        DeviceOs.Linux => "/srv/music",
        _ => "/path/to/music",
    };

    /// <summary>
    /// The typed path as the server needs it. "~" is the user's home folder, which only means something for a server
    /// on this computer (<paramref name="here"/>); the server itself doesn't know it.
    /// </summary>
    internal static string TypedPath(string typed, bool here)
    {
        var path = typed.Trim();
        if (!here || path != "~" && !path.StartsWith("~/", StringComparison.Ordinal)) return path;
        return Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[1..]);
    }

    /// <summary>The server's OS from api/Onboarding/system-info; null when it can't be read.</summary>
    internal static async Task<DeviceOs?> ServerOs(ICoralApi api)
    {
        try
        {
            // A test substitute answers null.
            return (await api.SystemInfo())?.Os;
        }
        catch (Exception e)
        {
            Guard.Log("system info", e);
            return null;
        }
    }

    protected override async Task Load()
    {
        FolderPlaceholder = PlaceholderFor(await ServerOs(Api), CanPickFolder);
        var folders = await Api.MusicFolders();
        Folders.Clear();
        foreach (var f in folders) Folders.Add(Row(f));
        if ((folders.Any(FolderScans.Busy) || DateTime.UtcNow < _readUntil) && !_watching) Watch().Forget();
    }

    /// <summary>
    /// The hub told of a scan: the rows follow it, also one started by another client. An older server lists a scan only
    /// once its files are counted, and this is how its row leaves "0 tracks" then.
    /// </summary>
    internal void ScanHeard()
    {
        if (Shell.CurrentPage == this && !_watching) Watch().Forget();
    }

    /// <summary>A folder of the library on this computer that isn't on this disk reads "Can’t find this folder".</summary>
    private FolderRow Row(MusicFolderDto f) => Shell.MissingFolders.Contains(f.Path)
        ? new FolderRow(f.Path, "Can’t find this folder", Missing: true)
        : new FolderRow(f.Path, Detail(f));

    /// <summary>The system's folder picker picked a folder: it is added at once.</summary>
    public async Task AddPicked(string path)
    {
        NewPath = path;
        await AddCommand.ExecuteAsync(null);
    }

    internal static string Detail(MusicFolderDto f) => FolderScans.Detail(f);

    /// <summary>While a scan runs or waits and the page is open, the counts follow it.</summary>
    private async Task Watch()
    {
        _watching = true;
        try
        {
            while (Shell.CurrentPage == this)
            {
                await Task.Delay(WatchEvery);
                var folders = await Api.MusicFolders();
                for (var i = 0; i < folders.Count && i < Folders.Count; i++) Folders[i] = Row(folders[i]);
                if (!folders.Any(FolderScans.Busy) && DateTime.UtcNow >= _readUntil) break;
            }
        }
        catch (CoralApiException e)
        {
            Shell.Failed(e);
        }
        finally
        {
            _watching = false;
        }
    }

    private bool CanAdd() => !string.IsNullOrWhiteSpace(NewPath);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task Add()
    {
        Message = null;
        await Guard.Run(async () =>
        {
            var folder = await Api.AddMusicFolder(TypedPath(NewPath, CanPickFolder));
            NewPath = "";
            _readUntil = FolderScans.ReadUntil(folder);
            await Reload();
            // The scan waits for the GPU answer; it starts once the offer closes.
            if (folder is { GpuOffer: { } offer })
                Shell.OpenGpuOffer(offer.DownloadBytes, GpuOfferStart.Offer, () =>
                {
                    if (Shell.CurrentPage == this) Reload().Forget();
                });
        }, "add a music folder", e =>
        {
            Message = Guard.DialogText(e);
            if (e is CoralApiException { Unreachable: true }) Shell.GoOffline();
        });
    }

    [RelayCommand]
    private async Task ScanAll() => await Shell.Guarded(async () =>
    {
        await Api.ScanAll();
        await Reload();
    });
}

/// <summary>
/// Sound analysis: progress or "Up to date", then "Tracks at once" with − and +. Changing it writes the
/// server's config, so it's sent only from the user's own press, 400ms after the last one.
/// </summary>
public sealed partial class SoundAnalysisPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Sound analysis";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    [ObservableProperty] private SoundAnalysisStatusDto? _status;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(LessCommand), nameof(MoreCommand))] private int _atOnce = 1;
    private int _sendVersion;
    private GpuGroupViewModel? _gpu;

    /// <summary>The GPU group under "Tracks at once" (admins, a server with a usable NVIDIA GPU).</summary>
    public GpuGroupViewModel Gpu => _gpu ??= new GpuGroupViewModel(Shell, () => Shell.CurrentPage == this);

    public bool Analysing => Status is { Analysing: true, TotalTracks: > 0 };
    public string Progress => Status is { } s ? $"{s.AnalysedTracks:N0} of {s.TotalTracks:N0}" : "";
    public double Fraction => Status is { TotalTracks: > 0 } s ? (double)s.AnalysedTracks / s.TotalTracks : 0;
    /// <summary>"About 2 h 45 min left" under the bar, once the server knows the speed.</summary>
    public string? TimeLeft => Status is { } s ? AnalysisNotice.TimeLeft(s) : null;
    public string Footer => Status is { } s
        ? $"More is faster. It uses more of the server’s processor. The server has {ModelExtensions.Count(s.CpuCores, "core")}."
        : "";

    protected override async Task Load()
    {
        var gpu = Gpu.Load();
        Status = await Api.SoundAnalysis();
        AtOnce = Status.MaxConcurrentInstances;
        if (Analysing) Watch().Forget();
        await gpu;
    }

    partial void OnStatusChanged(SoundAnalysisStatusDto? value)
    {
        OnPropertyChanged(nameof(Analysing));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(TimeLeft));
        OnPropertyChanged(nameof(Footer));
    }

    private async Task Watch()
    {
        try
        {
            while (Shell.CurrentPage == this && Analysing)
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                Status = await Api.SoundAnalysis();
            }
        }
        catch (CoralApiException e)
        {
            Shell.Failed(e);
        }
    }

    private bool CanLess() => AtOnce > 1;
    private bool CanMore() => Status is { } s && AtOnce < Math.Max(1, s.CpuCores);

    [RelayCommand(CanExecute = nameof(CanLess))] private void Less() => Change(AtOnce - 1);
    [RelayCommand(CanExecute = nameof(CanMore))] private void More() => Change(AtOnce + 1);

    private void Change(int n)
    {
        AtOnce = n;
        Send(++_sendVersion, n).Forget();
    }

    private async Task Send(int version, int n)
    {
        await Task.Delay(400);
        if (version != _sendVersion) return;
        await Shell.Guarded(() => Api.SetSoundAnalysisConcurrency(n));
    }
}

public sealed partial class ShellViewModel
{
    [RelayCommand] private void GoSettings() => Navigate(new SettingsPageViewModel(this));

    /// <summary>The "Can’t reach …" card and the Offline popover: Settings, with the focus on Library to switch.</summary>
    [RelayCommand] private void GoLibrarySettings() => Navigate(new SettingsPageViewModel(this) { FocusLibrary = true });

    public static string RoleName(UserRole role) => role == UserRole.Admin ? "Admin" : "User";

    public void SetAppearance(Appearance a)
    {
        SavePrefs(Prefs with { Appearance = a });
        ApplyAppearance(a);
    }

    public void ApplyAppearance(Appearance a)
    {
        if (Application.Current is { } app)
            app.RequestedThemeVariant = a switch { Appearance.Light => ThemeVariant.Light, Appearance.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default };
    }

    public void SetBitrate(int? bitrate)
    {
        SavePrefs(Prefs with { Bitrate = bitrate });
        Player.Bitrate = bitrate;
    }
}

/// <summary>A hidden track: 40px cover, title, "Artist · Album", and a Recommend again pill.</summary>
public sealed partial class HiddenTrackRow(ExcludedTrackDto excluded, Uri? cover, Func<HiddenTrackRow, Task> recommendAgain)
{
    public SimpleTrackDto Track => excluded.Track;
    public Uri? Cover { get; } = cover;
    public string Title => Track.Title;
    public string Line => $"{Track.ArtistLine()} · {Track.Album.Name}";
    public string RecommendAgainName => $"Recommend {Track.Title} again";

    [RelayCommand]
    private Task RecommendAgain() => recommendAgain(this);
}

/// <summary>
/// Settings › Hidden from recommendations: the lede and a card of hidden tracks, newest first, each with Recommend
/// again. Empty: how to hide one. A failed load: "Couldn’t load your hidden tracks."
/// </summary>
public sealed partial class HiddenTracksPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Hidden from recommendations";
    public override NavSection Section => NavSection.Settings;
    public override bool HasWash => false;

    public ObservableCollection<HiddenTrackRow> Rows { get; } = [];
    [ObservableProperty] private bool _hasRows;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _loadFailed;

    protected override async Task Load()
    {
        try
        {
            var list = await Api.ExcludedTracks();
            Rows.Clear();
            foreach (var e in list) Rows.Add(new HiddenTrackRow(e, Shell.Art(e.Artworks) ?? Shell.AlbumArt(e.Track.Album.Id), RecommendAgain));
            LoadFailed = false;
        }
        catch (Exception e)
        {
            Rows.Clear();
            LoadFailed = true;
            Shell.Failed(e);
        }
        Changed();
    }

    /// <summary>The row leaves at once and the toast shows; Undo puts it back (a reload, so the order stays newest first).</summary>
    private async Task RecommendAgain(HiddenTrackRow row)
    {
        if (!await Shell.RecommendAgain(row.Track, row.Cover, () => Reload().Forget())) return;
        Rows.Remove(row);
        Changed();
    }

    private void Changed()
    {
        HasRows = Rows.Count > 0;
        IsEmpty = !LoadFailed && Rows.Count == 0;
    }
}
