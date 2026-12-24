using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>A row of the Downloads page: the current download, a waiting one, or one on this computer.</summary>
public sealed partial class DownloadRow(DownloadsPageViewModel page, DownloadItem item) : ObservableObject
{
    public DownloadItem Item { get; } = item;
    public string Title => Item.Title;
    public bool IsArtist => Item.Scope == DownloadScope.Artist;
    public bool IsMosaic => Item.Scope == DownloadScope.Playlist;
    public bool IsCover => !IsArtist && !IsMosaic;
    public Uri? Cover { get; init; }
    public IReadOnlyList<Uri> Mosaic { get; init; } = [];
    public string Detail { get; init; } = "";
    public string Size { get; init; } = "";
    /// <summary>The first row of its card has no rule above it.</summary>
    public bool IsFirst { get; init; }

    // The current download.
    public double Fraction { get; init; }
    public string Status { get; init; } = "";
    public string TimeLeft { get; init; } = "";

    [RelayCommand] private void Stop() => page.Store.Stop(Item.Key);
    [RelayCommand] private void Remove() => page.Store.Remove(Item.Key);
}

/// <summary>
/// Downloads: storage, Downloading (the current one with progress, then the waiting ones), On this Mac,
/// the settings card (New downloads, Location) and Remove all downloads.
/// </summary>
public sealed partial class DownloadsPageViewModel : PageViewModel
{
    public DownloadsPageViewModel(ShellViewModel shell) : base(shell)
    {
        Store = shell.Downloads;
        Store.PropertyChanged += OnStoreChanged;
        // A folder deleted or unplugged while nothing downloads says so as soon as the page opens.
        Store.CheckLocation();
        Rebuild();
    }

    public DownloadStore Store { get; }
    public override string Heading => "Downloads";
    public override NavSection Section => NavSection.Downloads;
    public override bool HasWash => false;

    public ObservableCollection<DownloadRow> Downloading { get; } = [];
    public ObservableCollection<DownloadRow> OnDisk { get; } = [];
    [ObservableProperty] private DownloadRow? _current;
    public bool HasDownloading => Current is not null;
    public bool HasWaiting => Downloading.Count > 0;
    public bool HasOnDisk => OnDisk.Count > 0;
    public bool HasAny => Store.Items.Count > 0;

    public string OnThisComputer => $"On {DownloadFormat.ThisComputer}";
    public string StorageWhere => $"on {DownloadFormat.ThisComputer}";

    // MARK: Storage card

    /// <summary>The bar is 608 wide (the 640 column less the card's padding).</summary>
    private const double BarWidth = 608;

    [ObservableProperty] private string _coralSize = "";
    [ObservableProperty] private string _otherSize = "";
    [ObservableProperty] private string _freeSize = "";
    [ObservableProperty] private double _coralWidth;
    [ObservableProperty] private double _otherWidth;
    public string StorageLabel => $"Coral {CoralSize}, other {OtherSize}, free {FreeSize}";

    // MARK: Settings card

    public string NewDownloads => Shell.Prefs.NewDownloads switch
    {
        DownloadQuality.Original => "Original quality",
        DownloadQuality.Aac320 => "AAC 320 kbps",
        _ => "Ask",
    };

    /// <summary>The folder, with the home folder as ~.</summary>
    public string Location
    {
        get
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var path = Store.Location;
            return path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
        }
    }

    public IReadOnlyList<MenuEntry> NewDownloadsMenu() =>
        new[] { DownloadQuality.Ask, DownloadQuality.Original, DownloadQuality.Aac320 }.Select(q => new MenuEntry(
            q switch { DownloadQuality.Original => "Original quality", DownloadQuality.Aac320 => "AAC 320 kbps", _ => "Ask" }, null, () =>
            {
                Shell.SavePrefs(Shell.Prefs with { NewDownloads = q });
                OnPropertyChanged(nameof(NewDownloads));
            }) { Checked = q == Shell.Prefs.NewDownloads }).ToList();

    /// <summary>Use default: shown only when the folder isn't ~/Music/Coral.</summary>
    public bool HasUseDefault => !SamePath(Store.Location, DownloadStore.DefaultLocation);

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>Downloading waits: the folder is unavailable (an unplugged drive, no permission).</summary>
    public bool IsPaused => Store.LocationProblem is not null;

    /// <summary>Paused with nothing downloading: the notice sits above On this Mac instead.</summary>
    public bool IsPausedIdle => IsPaused && !HasDownloading;

    /// <summary>The notice says it once, with the action; the path shortened to its first and last folders.</summary>
    public string PausedNotice => $"Downloads paused. Coral can’t save to {ShortPath(Location)}. Connect the drive or choose another folder.";

    /// <summary>"/Volumes/Archive/Coral" as is; longer ones as "/private/…/downloads".</summary>
    internal static string ShortPath(string path)
    {
        if (path.Length <= 40) return path;
        var sep = path.Contains('\\') ? '\\' : '/';
        var parts = path.Split(sep, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return path;
        var lead = path.StartsWith(sep) ? sep.ToString() : "";
        return $"{lead}{parts[0]}{sep}…{sep}{parts[^1]}";
    }

    /// <summary>The line under Location: only for a Change Coral couldn't write (a missing folder has the notice).</summary>
    public string? LocationError => Store.Refused is { } folder ? $"Coral can’t write to “{FolderName(folder)}”. Choose another folder." : null;

    public bool HasLocationError => LocationError is not null;

    private static string FolderName(string folder) =>
        Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name ? name : folder;

    /// <summary>Change… (or Use default): the files move to the folder; one Coral can't write changes nothing.</summary>
    public void ChangeLocation(string folder)
    {
        if (Store.MoveTo(folder) is null) Shell.SavePrefs(Shell.Prefs with { DownloadLocation = Store.Location });
        _shape = null;
        Rebuild();
    }

    [RelayCommand]
    private void UseDefault() => ChangeLocation(DownloadStore.DefaultLocation);

    [RelayCommand]
    private void RemoveAll() => Shell.Modal = new ConfirmDialog("Remove all downloads?",
        $"This removes {DownloadFormat.Size(Store.BytesOnDisk)} of music from {DownloadFormat.ThisComputer}. You can download it again later.",
        "Remove all", () =>
        {
            Store.RemoveAll();
            Shell.Modal = null;
            return Task.CompletedTask;
        });

    protected override Task Load() => Task.CompletedTask;

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DownloadStore.Version)) Rebuild();
    }

    private string? _shape;

    private bool _driveFailed;

    private void Rebuild()
    {
        var downloading = Store.Downloading;
        Current = downloading.Count > 0 ? Row(downloading[0], current: true) : null;
        // Progress ticks every 250ms: the lists rebuild only when what's in them changes (keeps hover).
        var shape = $"{IsPaused}|" + string.Join(",", downloading.Select(i => i.Key)) + "|" + string.Join(",", Store.Done.Select(i => $"{i.Key}:{i.Entries.Count}"));
        if (shape != _shape)
        {
            _shape = shape;
            Downloading.Clear();
            foreach (var item in downloading.Skip(1)) Downloading.Add(Row(item, current: false));
            OnDisk.Clear();
            foreach (var item in Store.Done) OnDisk.Add(Row(item, current: false, first: OnDisk.Count == 0));
        }

        var coral = Store.BytesOnDisk;
        var drive = DownloadFormat.Drive(Store.Location);
        long total = 0, free = 0;
        try
        {
            if (drive is not null)
            {
                total = drive.TotalSize;
                free = drive.AvailableFreeSpace;
            }
        }
        catch (IOException e)
        {
            // Once: the page rebuilds with every bit of progress.
            if (!_driveFailed) Guard.Log("size of the downloads' drive", e);
            _driveFailed = true;
        }
        var other = Math.Max(0, total - free - coral);
        CoralSize = DownloadFormat.Size(coral);
        OtherSize = DownloadFormat.Size(other);
        FreeSize = DownloadFormat.Size(free);
        CoralWidth = total > 0 ? BarWidth * coral / total : 0;
        OtherWidth = total > 0 ? BarWidth * other / total : 0;
        OnPropertyChanged(nameof(StorageLabel));
        OnPropertyChanged(nameof(HasDownloading));
        OnPropertyChanged(nameof(HasWaiting));
        OnPropertyChanged(nameof(HasOnDisk));
        OnPropertyChanged(nameof(HasAny));
        OnPropertyChanged(nameof(Location));
        OnPropertyChanged(nameof(HasUseDefault));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsPausedIdle));
        OnPropertyChanged(nameof(PausedNotice));
        OnPropertyChanged(nameof(LocationError));
        OnPropertyChanged(nameof(HasLocationError));
    }

    private DownloadRow Row(DownloadItem item, bool current, bool first = false)
    {
        var size = Store.Size(item);
        var p = Store.Progress(item);
        var art = item.Art.Count > 0 ? item.Art : item.Entries.Select(e => e.Track.Album.Id).Distinct().Take(4).ToList();
        string detail;
        if (current)
            detail = item.Scope == DownloadScope.Album && item.Entries.Count > 0 ? item.Entries[0].Track.ArtistLine() : item.Kind;
        else if (!p.Complete)
        {
            var state = IsPaused ? "Paused" : "Waiting";
            detail = size > 0 ? $"{state} · {DownloadFormat.Size(size)}" : state;
        }
        else
        {
            var count = item.Scope == DownloadScope.Artist
                ? ModelExtensions.Count(item.Entries.Select(e => e.Track.Album.Id).Distinct().Count(), "release")
                : ModelExtensions.Count(item.Entries.Count, "track");
            detail = $"{item.Kind} · {count}" + (item.Quality == "aac:320" ? " · 320 kbps" : "");
        }
        var left = Store.SecondsLeft(item);
        return new DownloadRow(this, item)
        {
            Cover = art.Count > 0 ? Shell.AlbumArt(art[0]) : null,
            Mosaic = art.Select(a => Shell.AlbumArt(a)).OfType<Uri>().ToList(),
            Detail = detail,
            IsFirst = first,
            Size = DownloadFormat.Size(size),
            Fraction = p.Fraction,
            Status = IsPaused ? $"Paused · {p.Done} of {p.Total} downloaded"
                : $"{p.Done} of {p.Total} downloaded" + (Store.Speed > 0 ? $" · {DownloadFormat.Size((long)Store.Speed)}/s" : ""),
            TimeLeft = IsPaused ? "" : left is { } s ? s < 60 ? $"{Math.Max(1, (int)s)} s left" : $"{(int)Math.Ceiling(s / 60)} min left" : "",
        };
    }
}
