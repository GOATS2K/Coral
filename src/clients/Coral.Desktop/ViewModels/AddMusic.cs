using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>A folder on the wizard's list. Coral only counts its tracks; nothing is added before Done.</summary>
public sealed partial class PickedFolder(string path, AlbumsWithoutName names) : ObservableObject
{
    public string Path { get; } = path;
    public AlbumsWithoutName Names { get; } = names;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail), nameof(Error), nameof(HasError), nameof(Spoken))] private FolderCount? _count;
    /// <summary>Why Done couldn't add it.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Error), nameof(HasError), nameof(Spoken), nameof(CanCombine), nameof(CombineNote))] private FolderProblem? _problem;
    /// <summary>Why its tracks couldn't be counted.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Error), nameof(HasError), nameof(Spoken))] private string? _countFailed;

    /// <summary>The folders of Coral inside this one that Done takes into it: the user chose Combine.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CombineNote))] private IReadOnlyList<string>? _combineWith;
    public bool CanCombine => Problem?.Folders is not null;
    public string? CombineNote => CombineWith is not { } folders || Problem is not null ? null
        : $"Coral combines it with {(folders.Count == 1 ? AddMusicWizard.LastPart(folders[0]) : $"{folders.Count} folders")}. Plays, favourites and playlists stay.";

    public void Combine() => (CombineWith, Problem) = (Problem?.Folders, null);

    /// <summary>"Counting · 3,165", then "4,009 tracks".</summary>
    public string Detail => Count is { Done: true } c ? ModelExtensions.Count(c.Found, "track") : $"Counting · {Count?.Found ?? 0:N0}";
    public string? Error => Problem?.Message ?? Count?.Error ?? CountFailed;
    public bool HasError => Error is not null;
    /// <summary>What screen readers say when the row gets the focus.</summary>
    public string Spoken => HasError ? $"{Path}. {Error}" : Path;
    internal bool Counted => Count is { Done: true } || CountFailed is not null;
}

/// <summary>A path cut in two: the folders above, and the folder's own name with the separator before it.</summary>
public sealed record PathParts(string Above, string Name);

/// <summary>A row of the server's folder list; <paramref name="Up"/> is "Up one folder".</summary>
public sealed record DirectoryRow(string Path, string Name, bool Up = false);

/// <summary>The choice for albums without a name: the folder's name, or Unknown Album.</summary>
public interface IAlbumsWithoutNameChoice
{
    bool UnknownAlbum { get; }
    IRelayCommand UseFolderNameCommand { get; }
    IRelayCommand UseUnknownAlbumCommand { get; }
}

/// <summary>
/// Adding music: pick folders, then Done adds them all with one call. The same in the dialog (Settings, Home, the Mac
/// menu, the first start) and in the first setup. It runs on the UI thread; <see cref="Close"/> ends its requests.
/// </summary>
public sealed partial class AddMusicWizard : ObservableObject, IAlbumsWithoutNameChoice
{
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api;
    private readonly Action<MusicFoldersAddedDto?> _added;
    private readonly Action? _unreachable;
    private readonly CancellationTokenSource _closed = new();
    private CancellationTokenSource _listing = new();
    private IReadOnlyList<MusicFolderDto> _inCoral = [];
    private DeviceOs? _os;
    /// <summary>Setup shows "Can’t reach Coral": nothing is asked until <see cref="Back"/>.</summary>
    private bool _away;
    /// <summary>Setup: Done got no answer, so Coral may have the folders.</summary>
    private bool _lost;

    /// <param name="shell">Its API, whether it uses this computer, and the system's folder picker.</param>
    /// <param name="added">The folders are in Coral. Null when Done's answer was lost and they turned out to be there.</param>
    /// <param name="unreachable">The first setup: the server is gone, and the page shows it in the wizard's place.</param>
    public AddMusicWizard(ShellViewModel shell, Action<MusicFoldersAddedDto?> added, Action? unreachable = null)
    {
        _shell = shell;
        _api = shell.Api ?? throw new InvalidOperationException("Not signed in");
        _added = added;
        _unreachable = unreachable;
        Chosen.CollectionChanged += (_, _) => PathOrChosenChanged();
        Picked.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasPicked));
            PathOrChosenChanged();
        };
        Opening = Open();
    }

    /// <summary>For tests: how long after the last key a folder is listed, and how often a count is asked for.</summary>
    internal static TimeSpan TypingPause { get; set; } = TimeSpan.FromMilliseconds(250);
    internal static TimeSpan CountEvery { get; set; } = TimeSpan.FromSeconds(1);
    /// <summary>For tests: how often the folder list is asked for again while the server is away.</summary>
    internal static TimeSpan RetryAway { get; set; } = TimeSpan.FromSeconds(3);
    /// <summary>For tests: the first load.</summary>
    internal Task Opening { get; }

    [ObservableProperty] private string _path = "";

    /// <summary>Albums without a name: Unknown Album, else the folder's name. For all the folders picked together.</summary>
    [ObservableProperty] private bool _unknownAlbum;

    /// <summary>"Your folders": what Done adds.</summary>
    public ObservableCollection<PickedFolder> Picked { get; } = [];
    public bool HasPicked => Picked.Count > 0;

    /// <summary>With "Use this computer": the folders picked together in the system's window, before Add.</summary>
    public ObservableCollection<string> Chosen { get; } = [];
    public bool HasChosen => Chosen.Count > 0;

    /// <summary>"Use this computer": the system's folder window takes the place of the server's folder list.</summary>
    public bool UsesPicker => _shell.UsesThisComputer;

    /// <summary>The server's folders in the field's folder.</summary>
    public ObservableCollection<DirectoryRow> Directories { get; } = [];
    /// <summary>"No folders in here.", or why the folder can't be listed.</summary>
    [ObservableProperty] private string? _directoriesNote;

    /// <summary>The line above the buttons.</summary>
    [ObservableProperty] private string? _message;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(DoneCommand), nameof(AddCommand))] private bool _busy;

    /// <summary>The field's path. Windows' "Copy as path" puts quotation marks around it: they come off.</summary>
    private string Typed => Path.Trim() is ['"', .. var inner, '"'] ? inner.Trim() : Path.Trim();

    /// <summary>The folders in the field and from the system's window, as the server needs them.</summary>
    private IEnumerable<string> Next => Typed is { Length: > 0 } typed ? Chosen.Append(Expand(typed)) : Chosen;

    private bool InCoral(string path) => _inCoral.Any(f => Same(f.Path, path));
    private bool OnList(string path) => Picked.Any(f => Same(f.Path, path));

    /// <summary>A folder is picked but not on the list yet: Add is the next step.</summary>
    public bool Picking => Next.Any(p => !InCoral(p) && !OnList(p));

    /// <summary>"In Coral" or "Added" for a folder that needs no Add.</summary>
    public string AddLabel => Picking || Next.FirstOrDefault() is not { } first ? "Add" : InCoral(first) ? "In Coral" : "Added";

    private void PathOrChosenChanged()
    {
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(Picking));
        OnPropertyChanged(nameof(AddLabel));
        AddCommand.NotifyCanExecuteChanged();
        DoneCommand.NotifyCanExecuteChanged();
    }

    partial void OnPathChanged(string value)
    {
        PathOrChosenChanged();
        List(TypingPause).Forget();
    }

    /// <summary>
    /// "~" is the user's home folder, which only means something with "Use this computer"; the server doesn't know it.
    /// </summary>
    private string Expand(string typed) =>
        UsesPicker && (typed == "~" || typed.StartsWith("~/", StringComparison.Ordinal))
            ? System.IO.Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), typed[1..])
            : typed;

    /// <summary>The same folder, as the server compares them: case counts on Linux only.</summary>
    private bool Same(string a, string b)
    {
        return string.Equals(Key(a), Key(b),
            _os is DeviceOs.Windows or DeviceOs.MacOS ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        string Key(string p)
        {
            if (_os == DeviceOs.Windows) p = p.Replace('/', '\\');
            var trimmed = p.TrimEnd(_os == DeviceOs.Windows ? '\\' : '/');
            return trimmed.Length > 0 ? trimmed : p;
        }
    }

    private static bool IsWindowsPath(string p) => p is [_, ':', ..] && char.IsAsciiLetter(p[0]) || p.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>The folder above; "" (the list of drives) above a drive, a network share and "/".</summary>
    internal static string ParentOf(string path)
    {
        char[] separators = IsWindowsPath(path) ? ['\\', '/'] : ['/'];
        var p = path.TrimEnd(separators);
        // \\server\share
        if (p.StartsWith(@"\\", StringComparison.Ordinal) && p[2..].Split(separators).Length <= 2) return "";
        var cut = p.LastIndexOfAny(separators);
        return cut < 0 ? "" : cut == 0 ? "/" : p[..cut];
    }

    /// <summary>The path up to its last folder, and that folder with the separator before it.</summary>
    internal static PathParts Split(string path)
    {
        char[] separators = IsWindowsPath(path) ? ['\\', '/'] : ['/'];
        var cut = path.TrimEnd(separators).LastIndexOfAny(separators);
        return cut > 0 ? new PathParts(path[..cut], path[cut..]) : new PathParts("", path);
    }

    internal static string LastPart(string path) =>
        path.Split(IsWindowsPath(path) ? ['\\', '/'] : ['/'], StringSplitOptions.RemoveEmptyEntries) is [.., var last] ? last : path;

    private async Task Open()
    {
        List(TimeSpan.Zero).Forget();
        await Ask(async ct =>
        {
            _inCoral = await _api.MusicFolders(ct) ?? [];
            _os = (await _api.SystemInfo(ct))?.Os;
            PathOrChosenChanged();
        }, "read the music folders");
    }

    /// <summary>
    /// One request. A gone server shows the setup's "Can’t reach Coral" or the app's offline card; any other failure goes
    /// to <paramref name="failed"/>. Nothing shows once the request is no longer wanted.
    /// </summary>
    /// <param name="what">For the log.</param>
    private Task Ask(Func<CancellationToken, Task> request, string what, Action<Exception>? failed = null, CancellationToken? until = null)
    {
        var ct = until ?? _closed.Token;
        return Guard.Run(() => request(ct), what, e =>
        {
            if (ct.IsCancellationRequested) return;
            var unreachable = e is CoralApiException { Unreachable: true };
            if (unreachable && _unreachable is not null)
            {
                _away = true;
                _unreachable();
                return;
            }
            failed?.Invoke(e);
            if (unreachable) _shell.GoOffline();
        });
    }

    // MARK: The server's folder list

    /// <summary>Lists the field's folder after <paramref name="pause"/>; a newer call takes its place.</summary>
    private async Task List(TimeSpan pause)
    {
        if (UsesPicker) return;
        _listing.Cancel();
        if (_closed.IsCancellationRequested) return;
        var listing = _listing = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        var path = Typed;
        await Ask(async ct =>
        {
            if (pause > TimeSpan.Zero) await Task.Delay(pause, ct);
            var folders = path.Length == 0 ? await _api.RootDirectories(ct) : await _api.ListDirectories(path, ct);
            ct.ThrowIfCancellationRequested();
            Show(folders, folders.Count == 0 ? "No folders in here." : null);
        }, "list the server's folders", e =>
        {
            Show([], Guard.DialogText(e));
            // The server was away: the list comes when it is back.
            if (e is CoralApiException { Unreachable: true }) List(RetryAway).Forget();
        }, listing.Token);

        void Show(IReadOnlyList<string> folders, string? note)
        {
            Directories.Clear();
            if (path.Length > 0) Directories.Add(new DirectoryRow(ParentOf(path), "Up one folder", Up: true));
            foreach (var f in folders) Directories.Add(new DirectoryRow(f, LastPart(f)));
            DirectoriesNote = note;
        }
    }

    /// <summary>A click in the list: the folder goes in the field and is listed at once.</summary>
    [RelayCommand]
    private Task Go(DirectoryRow row)
    {
        Path = row.Path;
        return List(TimeSpan.Zero);
    }

    // MARK: The list of folders

    /// <summary>The system's window. One folder goes in the field; several are listed until Add.</summary>
    [RelayCommand]
    private Task ChooseFolders() => _shell.Guarded(async () =>
    {
        if (_shell.PickFolders is not { } pick || await pick() is not { Count: > 0 } folders || _closed.IsCancellationRequested) return;
        Chosen.Clear();
        if (folders is [var one]) Path = one;
        else
        {
            Path = "";
            foreach (var f in folders) Chosen.Add(f);
        }
    });

    private bool CanAdd() => Picking && !Busy;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var names = UnknownAlbum ? AlbumsWithoutName.UnknownAlbum : AlbumsWithoutName.FolderName;
        foreach (var path in Next.ToList())
        {
            if (InCoral(path) || OnList(path)) continue;
            var folder = new PickedFolder(path, names);
            Picked.Add(folder);
            Count(folder).Forget();
        }
        ListChanged();
        Chosen.Clear();
        Path = "";
        UnknownAlbum = false;
        List(TimeSpan.Zero).Forget();
    }

    [RelayCommand]
    private void Remove(PickedFolder folder)
    {
        if (Busy) return;
        Picked.Remove(folder);
        ListChanged();
    }

    /// <summary>A problem between two folders may be gone now. The others are about the folder itself.</summary>
    private void ListChanged()
    {
        Message = null;
        foreach (var f in Picked)
            if (f.Problem?.Reason is FolderProblemReason.InsideMusicFolder or FolderProblemReason.ContainsMusicFolder or FolderProblemReason.Repeated)
                f.Problem = null;
    }

    /// <summary>Asks once a second until the count ends. The server stops one that nobody asks about.</summary>
    private async Task Count(PickedFolder folder)
    {
        while (!_closed.IsCancellationRequested && Picked.Contains(folder) && !folder.Counted)
        {
            // While the server is away nobody asks: the offline watch says when it is back.
            if (!Busy && !_away && !_shell.Offline)
                await Ask(async ct => folder.Count = await _api.CountMusic(folder.Path, ct), "count a folder's music", e =>
                {
                    if (e is not CoralApiException { Unreachable: true }) folder.CountFailed = Guard.DialogText(e);
                });
            if (!folder.Counted) await Task.Delay(CountEvery);
        }
    }

    /// <summary>Enter: adds the folder in the field. With an empty field it is Done.</summary>
    public void Enter()
    {
        if (AddCommand.CanExecute(null)) AddCommand.Execute(null);
        else if (Path.Trim().Length == 0 && !HasChosen && DoneCommand.CanExecute(null)) DoneCommand.Execute(null);
    }

    // MARK: Done

    /// <summary>Done came back with problems: the list shows the first one.</summary>
    public event Action? Refused;

    private bool CanDone() => HasPicked && !Busy;

    /// <summary>Adds every folder on the list, or none: then each problem shows at its folder.</summary>
    [RelayCommand(CanExecute = nameof(CanDone))]
    private async Task Done()
    {
        Busy = true;
        Message = null;
        MusicFoldersAddedDto? added = null;
        Exception? failure = null;
        await Guard.Run(async () => added = await _api.AddMusicFolders(new AddMusicFoldersRequest
        {
            Folders = Picked.Select(f => new AddMusicFolderRequest { Path = f.Path, AlbumsWithoutName = f.Names, CombineWith = f.CombineWith }).ToList(),
        }, _closed.Token), "add music folders", e => failure = e);
        if (added is not null) Finish(added);
        else if (failure is not null && !_closed.IsCancellationRequested) await NotAdded(failure);
        Busy = false;
    }

    private void Finish(MusicFoldersAddedDto? added) => Guard.Attempt(() => _added(added), "show the added music folders");

    private async Task NotAdded(Exception e)
    {
        switch (e)
        {
            case CoralApiException { Unreachable: true } when _unreachable is not null:
                _lost = _away = true;
                _unreachable();
                break;
            case CoralApiException { Unreachable: true }:
                if (await Arrived()) return;
                Message = Guard.DialogText(e);
                _shell.GoOffline();
                break;
            case CoralApiException { FolderProblems: { Count: > 0 } problems }:
                foreach (var f in Picked) f.Problem = problems.FirstOrDefault(p => p.Path == f.Path);
                Refused?.Invoke();
                break;
            default:
                Message = Guard.DialogText(e);
                break;
        }
    }

    /// <summary>Done got no answer: Coral may have added the folders all the same.</summary>
    private async Task<bool> Arrived()
    {
        if (!await Guard.Run(ReadInCoral, "read the music folders after Done")) return false;
        if (!Picked.All(f => InCoral(f.Path))) return false;
        Finish(null);
        return true;
    }

    private async Task ReadInCoral()
    {
        _inCoral = await _api.MusicFolders(_closed.Token);
        PathOrChosenChanged();
    }

    /// <summary>
    /// Setup's Try again: throws while the server is still away. Then the wizard goes on with what was picked, or ends
    /// when a Done without an answer had added the folders.
    /// </summary>
    internal async Task Back()
    {
        await ReadInCoral();
        _away = false;
        if (_lost)
        {
            _lost = false;
            if (Picked.All(f => InCoral(f.Path)))
            {
                Finish(null);
                return;
            }
        }
        List(TimeSpan.Zero).Forget();
    }

    /// <summary>The wizard is gone: its requests end, and nothing more is added.</summary>
    internal void Close() => _closed.Cancel();

    [RelayCommand] private void UseFolderName() => UnknownAlbum = false;
    [RelayCommand] private void UseUnknownAlbum() => UnknownAlbum = true;
}

/// <summary>"Music folder": what albums without a name are called in a folder that is in Coral.</summary>
public sealed partial class MusicFolderDialog(ICoralApi api, MusicFolderDto folder, Action<MusicFolderDto> saved, Action remove)
    : ObservableObject, IAlbumsWithoutNameChoice
{
    private readonly bool _was = folder.AlbumsWithoutName == AlbumsWithoutName.UnknownAlbum;

    public string Path { get; } = folder.Path;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveCommand))] private bool _unknownAlbum = folder.AlbumsWithoutName == AlbumsWithoutName.UnknownAlbum;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SaveCommand))] private bool _busy;
    [ObservableProperty] private string? _message;

    [RelayCommand] private void UseFolderName() => UnknownAlbum = false;
    [RelayCommand] private void UseUnknownAlbum() => UnknownAlbum = true;

    /// <summary>"Remove folder": asks first (<see cref="RemoveFolderDialog"/>).</summary>
    [RelayCommand] private void Remove() => remove();

    private bool CanSave() => UnknownAlbum != _was && !Busy;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        Busy = true;
        Message = null;
        await Guard.Run(async () => saved(await api.ChangeMusicFolder(folder.Id, UnknownAlbum ? AlbumsWithoutName.UnknownAlbum : AlbumsWithoutName.FolderName)),
            "change a music folder", e => Message = Guard.DialogText(e));
        Busy = false;
    }
}

/// <summary>
/// Asks before a folder leaves Coral, with what goes. Remove is off until Coral has counted. Cancel goes back to
/// <paramref name="back"/>.
/// </summary>
public sealed partial class RemoveFolderDialog(ICoralApi api, MusicFolderDto folder, Func<Task> removed, object? back) : ObservableObject, IDialogOver
{
    public string Path { get; } = folder.Path;
    public object? Back { get; } = back;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasTracks), nameof(Leaves))] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private FolderRemoval? _removal;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))] private bool _busy;
    [ObservableProperty] private string? _message;

    public bool HasTracks => Removal is { Tracks: > 0 };
    public string Leaves => Removal switch
    {
        null or { Tracks: 0 } => "The files stay on the disk.",
        { Tracks: 1, Albums: 0 } => "1 track leaves Coral. In playlists the track stays, greyed out. The files stay on the disk.",
        var r => $"{ModelExtensions.Count(r.Tracks, "track")}{(r.Albums > 0 ? $" and {ModelExtensions.Count(r.Albums, "album")}" : "")} leave Coral. "
            + $"In playlists the {(r.Tracks == 1 ? "track stays" : "tracks stay")}, greyed out. The files stay on the disk.",
    };

    internal Task Count() => Guard.Run(async () => Removal = await api.CountRemoval(folder.Id), "count what a music folder has", e => Message = Guard.DialogText(e));

    private bool CanConfirm() => Removal is not null && !Busy;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private async Task Confirm()
    {
        Busy = true;
        Message = null;
        await Guard.Run(async () =>
        {
            await api.RemoveMusicFolder(folder.Id);
            await removed();
        }, "remove a music folder", e => Message = Guard.DialogText(e));
        Busy = false;
    }
}

public sealed partial class ShellViewModel
{
    private bool _addMusicWaits;

    /// <summary>
    /// The wizard over the page the user is on: Settings › Music folders, Home, the Mac menu, and the first start with
    /// an empty library. Another dialog open at the time (on a first start, the one that says why nothing plays) goes
    /// first: the wizard opens when it closes.
    /// </summary>
    internal void OpenAddMusic()
    {
        if (Api is null) return;
        if (Modal is not null)
        {
            _addMusicWaits = true;
            return;
        }
        AddMusicWizard? wizard = null;
        wizard = new AddMusicWizard(this, added =>
        {
            if (Modal == wizard) Modal = null;
            MusicAdded(added);
        });
        Modal = wizard;
    }

    /// <summary>
    /// The wizard added folders: the open page shows their scan. A big folder's scan waits for the GPU answer. Null:
    /// the answer was lost, so the server is asked whether scans wait for it.
    /// </summary>
    internal void MusicAdded(MusicFoldersAddedDto? added)
    {
        if (added is { GpuOffer: { } offer }) OpenGpuOffer(offer.DownloadBytes, GpuOfferStart.Offer, ReloadFolders);
        else if (added is null) CheckHeldScans().Forget();
        if (CurrentPage is MusicFoldersPageViewModel page && added is not null) page.Changed(added.Folders);
        ReloadFolders();
    }

    /// <summary>The page that shows the folders' scans.</summary>
    private void ReloadFolders()
    {
        if (CurrentPage is HomePageViewModel or MusicFoldersPageViewModel) CurrentPage.Reload().Forget();
    }
}
