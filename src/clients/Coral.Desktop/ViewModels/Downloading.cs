using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>What a download is of.</summary>
public sealed record ScopeRef(DownloadScope Scope, Guid Id);

/// <summary>Offline marks for anything with a menu target.</summary>
public static class DownloadMarks
{
    public static ScopeRef? Of(MenuTarget? target) => target switch
    {
        TrackTarget t => new ScopeRef(DownloadScope.Track, t.Track.Id),
        AlbumTarget a => new ScopeRef(DownloadScope.Album, a.Id),
        ArtistTarget a => new ScopeRef(DownloadScope.Artist, a.Id),
        PlaylistTarget p => new ScopeRef(DownloadScope.Playlist, p.Id),
        _ => null,
    };

    /// <summary>A greyed item was clicked offline: the shell says why (the toast). Set by the shell.</summary>
    public static Action<MenuTarget>? Blocked { get; set; }

    /// <summary>Offline and nothing of it on disk: greyed at .4, won't play, still opens.</summary>
    public static bool Missing(this DownloadStore store, MenuTarget? target) =>
        store.Offline && Of(target) is { } r && !store.HasLocal(r.Scope, r.Id);
}

/// <summary>Format lines and size estimates for the quality dialog (iOS DownloadFormat).</summary>
public static class DownloadFormat
{
    private static readonly HashSet<string> Lossless = ["flac", "alac", "wav", "aiff", "ape", "wavpack", "pcm", "dsd", "wmalossless"];

    public static bool IsLossless(SimpleTrackDto t) => Lossless.Contains(t.Format?.Codec?.ToLowerInvariant() ?? "");

    /// <summary>"FLAC • 24-bit / 44.1kHz", "MP3 • 320 kbps / 44.1kHz", "FLAC • Mixed", "Mixed"; null when a codec is unknown.</summary>
    public static string? Line(IReadOnlyList<SimpleTrackDto> tracks)
    {
        var formats = tracks.Select(t => t.Format).ToList();
        if (formats.Count == 0 || formats.Any(f => f?.Codec is null)) return null;
        var codecs = formats.Select(f => f!.Codec!.ToLowerInvariant()).Distinct().ToList();
        if (codecs.Count != 1) return "Mixed";
        var name = codecs[0].ToUpperInvariant();
        var rates = formats.Select(f => f!.SampleRate).Distinct().ToList();
        var rate = rates.Count == 1 ? Khz(rates[0]) : null;
        if (Lossless.Contains(codecs[0]))
        {
            var depths = formats.Select(f => f!.BitDepth).Distinct().ToList();
            return rate is not null && depths is [{ } depth] ? $"{name} • {depth}-bit / {rate}" : $"{name} • Mixed";
        }
        if (rate is null) return $"{name} • Mixed";
        var kbps = formats.Select(f => f!.Bitrate).Distinct().ToList();
        return kbps is [var k] && k > 0 ? $"{name} • {k} kbps / {rate}" : $"{name} • {rate}";
    }

    private static string Khz(int hz)
    {
        var k = hz / 1000.0;
        return Math.Abs(k - Math.Round(k)) < 0.001 ? $"{(int)Math.Round(k)}kHz" : $"{k:0.0}kHz";
    }

    /// <summary>The size estimate from each track's bitrate and length.</summary>
    public static long OriginalBytes(IEnumerable<SimpleTrackDto> tracks) => tracks.Sum(t => Bytes(t.Format?.Bitrate ?? 0, t));

    /// <summary>AAC 320 for lossless tracks; lossy ones download as they are (never lossy to lossy).</summary>
    public static long AacBytes(IEnumerable<SimpleTrackDto> tracks) =>
        tracks.Sum(t => Bytes(IsLossless(t) ? 320 : t.Format?.Bitrate ?? 0, t));

    private static long Bytes(int kbps, SimpleTrackDto t) => (long)kbps * 125 * t.DurationInSeconds;

    /// <summary>"412 MB", "4.2 MB", "1.9 GB": one decimal for GB, and for MB under 10 (iOS byteSize).</summary>
    public static string Size(long bytes)
    {
        double gb = bytes / 1e9, mb = bytes / 1e6;
        if (gb >= 1) return $"{gb:0.0} GB";
        if (mb >= 10) return $"{mb:0} MB";
        if (mb >= 1) return $"{mb:0.0} MB";
        return $"{bytes / 1e3:0} KB";
    }

    /// <summary>"this Mac", "this PC", "this computer".</summary>
    public static string ThisComputer => OperatingSystem.IsMacOS() ? "this Mac" : OperatingSystem.IsWindows() ? "this PC" : "this computer";

    private static bool _driveLogged;

    /// <summary>The drive the downloads go to.</summary>
    public static DriveInfo? Drive(string folder)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            // On macOS the data volume is where home lives; "/" reports the sealed system volume.
            if (OperatingSystem.IsMacOS() && root == "/" && Directory.Exists("/System/Volumes/Data")) root = "/System/Volumes/Data";
            return root is null ? null : new DriveInfo(root);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Once: the Downloads page asks with every bit of progress.
            if (!_driveLogged) Services.Guard.Log($"the drive of {folder}", e);
            _driveLogged = true;
            return null;
        }
    }
}

/// <summary>One choice in the quality dialog: a 68px r12 box, 2px accent ring when chosen.</summary>
public sealed partial class QualityOption(string value, string title, string? detail, string? size) : ObservableObject
{
    public string Value { get; } = value;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public bool HasDetail => Detail is not null;
    public string? Size { get; } = size;
    [ObservableProperty] private bool _selected;
}

/// <summary>
/// Quality dialog (the playlist name dialog at 440px): "Download &lt;name&gt;", "N tracks · X GB free on this Mac", Original
/// quality (format, size) and AAC 320 kbps ("Converts lossless tracks"), Cancel and Download. Already-lossy music
/// offers Original quality only (as on iOS).
/// </summary>
public sealed partial class DownloadQualityDialog : ObservableObject
{
    private readonly Action<string> _start;

    public DownloadQualityDialog(string name, IReadOnlyList<SimpleTrackDto>? tracks, string location, Action<string> start)
    {
        _start = start;
        Title = $"Download {name}";
        var free = DownloadFormat.Drive(location)?.AvailableFreeSpace;
        Subtitle = string.Join(" · ", new[]
        {
            tracks is null ? null : ModelExtensions.Count(tracks.Count, "track"),
            free is { } f ? $"{DownloadFormat.Size(f)} free on {DownloadFormat.ThisComputer}" : null,
        }.OfType<string>());
        var options = new List<QualityOption>
        {
            new("original", "Original quality", tracks is null ? null : DownloadFormat.Line(tracks),
                tracks is null ? null : DownloadFormat.Size(DownloadFormat.OriginalBytes(tracks))) { Selected = true },
        };
        if (tracks is null || tracks.Any(DownloadFormat.IsLossless))
            options.Add(new QualityOption("aac:320", "AAC 320 kbps", "Converts lossless tracks",
                tracks is null ? null : DownloadFormat.Size(DownloadFormat.AacBytes(tracks))));
        Options = options;
    }

    public string Title { get; }
    public string Subtitle { get; }
    public IReadOnlyList<QualityOption> Options { get; }

    [RelayCommand]
    private void Choose(QualityOption option)
    {
        foreach (var o in Options) o.Selected = o == option;
    }

    [RelayCommand]
    private void Confirm() => _start(Options.First(o => o.Selected).Value);
}

public sealed partial class ShellViewModel
{
    /// <summary>
    /// Starts a download: with New downloads on Ask, through the quality dialog; otherwise at the saved quality
    /// (AAC only re-encodes lossless music, so all-lossy music goes as it is).
    /// </summary>
    public void StartDownload(DownloadScope scope, Guid id, string name, string kind, IReadOnlyList<Guid> art,
        IReadOnlyList<SimpleTrackDto>? tracks)
    {
        void Start(string quality)
        {
            Modal = null;
            Downloads.Download(new DownloadItem(scope, id, name, kind, art, quality, null,
                tracks?.Select(t => new DownloadEntry(t)).ToList() ?? [], DateTimeOffset.Now));
        }

        switch (Prefs.NewDownloads)
        {
            case DownloadQuality.Original:
                Start("original");
                break;
            case DownloadQuality.Aac320:
                Start(tracks is not null && !tracks.Any(DownloadFormat.IsLossless) ? "original" : "aac:320");
                break;
            default:
                Modal = new DownloadQualityDialog(name, tracks, Downloads.Location, Start);
                break;
        }
    }

    // MARK: Offline toasts (same as iOS)

    private const string BackOnline = "It’ll play when you’re back online.";

    private void OfflineToast(string title, string detail, string tail = "") =>
        ShowToast(new ToastViewModel(null, title, null) { Icon = Theme.Icons.CloudOff, Detail = detail, Tail = tail });

    /// <summary>
    /// A greyed track, album, playlist or artist was clicked offline. A track names itself in full ("(feat. …)"
    /// included); a long title wraps, then shortens, but " isn’t downloaded" always shows.
    /// </summary>
    public void ShowNotDownloaded(MenuTarget target)
    {
        if (target is TrackTarget t) OfflineToast(t.Track.Title, BackOnline, " isn’t downloaded");
        else OfflineToast("Nothing here is downloaded", BackOnline);
    }

    /// <summary>Play or Shuffle on a page with nothing on this computer.</summary>
    public void ShowNothingDownloaded() => OfflineToast("Nothing here is downloaded", BackOnline);

    /// <summary>New playlist while offline.</summary>
    public void ShowOfflineNewPlaylist() => OfflineToast("You’re offline", "You can make playlists when you’re back online.");

    /// <summary>Reordering a playlist while offline (#408).</summary>
    public void ShowOfflinePlaylistChange() => OfflineToast("You’re offline", "You can change playlists when you’re back online.");

    /// <summary>Start radio while offline (#120).</summary>
    public void ShowOfflineRadio() => OfflineToast("You’re offline", "You can start a radio when you’re back online.");

    /// <summary>The download circle (or a menu's Download) while offline.</summary>
    public void ShowOfflineDownload() => OfflineToast("You’re offline", "You can download music when you’re back online.");

    /// <summary>Don’t recommend / Recommend again (menu, Settings row or pill) while offline.</summary>
    public void ShowOfflineRecommendations() => OfflineToast("You’re offline", "You can change recommendations when you’re back online.");

    public void DownloadAlbum(AlbumDto album) =>
        StartDownload(DownloadScope.Album, album.Id, album.Name, AlbumKind(album.Type), [album.Id], SortedAlbumTracks(album));

    public void DownloadPlaylist(PlaylistDto p) =>
        StartDownload(DownloadScope.Playlist, p.Id, p.Name, "Playlist",
            p.Tracks.OrderBy(t => t.Position).Select(t => t.Track.Album.Id).Distinct().Take(4).ToList(),
            p.Tracks.OrderBy(t => t.Position).Select(t => t.Track).ToList());

    public void DownloadArtist(Guid id, string name) => StartDownload(DownloadScope.Artist, id, name, "Artist", [], null);

    public void DownloadTrack(SimpleTrackDto t) => StartDownload(DownloadScope.Track, t.Id, t.Title, "Track", [t.Album.Id], [t]);

    private static string AlbumKind(AlbumType? type) => type switch
    {
        AlbumType.EP => "EP",
        AlbumType.Single => "Single",
        AlbumType.Compilation => "Compilation",
        _ => "Album",
    };

    /// <summary>The menus' Download / Remove download row for anything with a target (never hidden).</summary>
    internal MenuEntry DownloadEntry(MenuTarget target)
    {
        var r = DownloadMarks.Of(target)!;
        var on = r.Scope == DownloadScope.Track ? Downloads.Local(r.Id) is not null : Downloads.Find(r.Scope, r.Id) is not null;
        if (on)
            return new MenuEntry("Remove download", Theme.Icons.TrashOutline, () =>
            {
                if (r.Scope == DownloadScope.Track) Downloads.RemoveTrack(r.Id);
                else Downloads.Remove($"{r.Scope}:{r.Id}");
            });
        return new MenuEntry("Download", Theme.Icons.Download, () => Guarded(async () =>
        {
            if (Offline)
            {
                ShowOfflineDownload();
                return;
            }
            switch (target)
            {
                case TrackTarget t: DownloadTrack(t.Track); break;
                case AlbumTarget a: DownloadAlbum(await Api!.Album(a.Id)); break;
                case ArtistTarget a: DownloadArtist(a.Id, a.Name); break;
                case PlaylistTarget p: DownloadPlaylist(await Api!.Playlist(p.Id)); break;
            }
        }).Forget());
    }
}

/// <summary>
/// Album and playlist pages: the 40px download circle after Shuffle (↓ idle, an accent ring with a stop square
/// while downloading, ✓ once done), dimmed offline; and the offline state of the page (details line, Play/Shuffle).
/// </summary>
public sealed partial class PageDownload : ObservableObject
{
    private readonly DownloadStore _store;
    private readonly DownloadScope _scope;
    private readonly Guid _id;
    private readonly Action _start;
    private readonly Func<IReadOnlyList<SimpleTrackDto>> _tracks;

    /// <summary>Clicked while offline (the circle needs the server).</summary>
    public Action? OfflineClick { get; init; }

    public PageDownload(DownloadStore store, DownloadScope scope, Guid id, Action start, Func<IReadOnlyList<SimpleTrackDto>> tracks)
    {
        _store = store;
        _scope = scope;
        _id = id;
        _start = start;
        _tracks = tracks;
        _store.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DownloadStore.Version) or nameof(DownloadStore.Offline)) Refresh();
        };
    }

    public DownloadState State => _store.State(_scope, _id);
    public bool IsIdle => State == DownloadState.None;
    public bool IsDownloading => State == DownloadState.Downloading;
    public bool IsDone => State == DownloadState.Downloaded;
    public double Fraction => _store.Find(_scope, _id) is { } item ? _store.Progress(item).Fraction : 0;
    public bool Offline => _store.Offline;

    /// <summary>Tracks of this page on this computer.</summary>
    public int LocalCount => _tracks().Count(t => _store.Local(t.Id) is not null);

    /// <summary>Offline with nothing here on this computer: Play and Shuffle are disabled at .4.</summary>
    public bool CanPlay => !Offline || LocalCount > 0;

    public string Label => State switch
    {
        DownloadState.Downloading => "Stop download",
        DownloadState.Downloaded => "Downloaded",
        _ => "Download",
    };

    [RelayCommand]
    private void Click()
    {
        if (Offline)
        {
            OfflineClick?.Invoke();
            return;
        }
        switch (State)
        {
            case DownloadState.None: _start(); break;
            case DownloadState.Downloading: _store.Stop($"{_scope}:{_id}"); break;
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(IsDownloading));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(Fraction));
        OnPropertyChanged(nameof(Offline));
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(Label));
        Changed?.Invoke();
    }

    /// <summary>The page's details line follows (offline: "N of M tracks downloaded").</summary>
    public event Action? Changed;
}
