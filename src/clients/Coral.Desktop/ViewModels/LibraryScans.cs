using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// The scan card on Home: how far the server is with reading the music folders. Only scans of a whole folder count, not
/// the few files the file watcher picks up. The server scans folders one after another, so a folder that is done stays
/// in the numbers until the last one is. A first scan shows from the moment it is queued; a rescan only once it found
/// files to read, so a rescan with nothing new shows no card.
/// </summary>
public sealed partial class LibraryScans : ObservableObject
{
    /// <summary>The scans the hub told of.</summary>
    private readonly Dictionary<Guid, ScanProgress> _scans = [];
    /// <summary>
    /// Scans only Home's last folder read listed (the hub hasn't told of them). Each read replaces them all, so one the
    /// server no longer lists goes with the next read.
    /// </summary>
    private Dictionary<Guid, ScanProgress> _fromFolders = [];
    /// <summary>Scans the hub said ended: a folder read from just before the end doesn't bring them back.</summary>
    private readonly HashSet<Guid> _ended = [];
    /// <summary>Folders whose scan waits for the GPU answer: no hub event tells of them, Home's folder reads do.</summary>
    private readonly HashSet<Guid> _held = [];
    private int _hiding;

    /// <summary>
    /// "Waiting to scan", "Scanning", "Scanning · 12,400 files found", then "Scanning · 3,240 of 8,300 tracks"; null
    /// shows no card.
    /// </summary>
    [ObservableProperty] private string? _line;
    [ObservableProperty] private double _fraction;
    /// <summary>The files are counted: the ring shows how far. Before that a spinner turns in its place.</summary>
    [ObservableProperty] private bool _hasTotal;

    /// <summary>The card came or went (Home's empty state shows only without it).</summary>
    public event Action? LineShown;

    partial void OnLineChanged(string? oldValue, string? newValue)
    {
        if (oldValue is null != newValue is null) LineShown?.Invoke();
    }

    /// <summary>How long the card stays after a folder, so it doesn't go and come back when the next folder starts.</summary>
    internal TimeSpan Linger { get; init; } = TimeSpan.FromSeconds(1);

    public void Running(IReadOnlyList<ScanProgress> scans)
    {
        _scans.Clear();
        foreach (var s in scans.Where(Shows)) _scans[s.RequestId] = s;
        Update();
    }

    public void Moved(ScanProgress scan)
    {
        // One event per analysed track comes after the last track is in: nothing for the card.
        if (_scans.TryGetValue(scan.RequestId, out var known) ? known.IndexingDone : !Shows(scan)) return;
        _scans[scan.RequestId] = scan;
        Update();
    }

    public void Ended(Guid requestId)
    {
        _ended.Add(requestId);
        if (_fromFolders.Remove(requestId)) Update();
        if (!_scans.TryGetValue(requestId, out var scan) || scan.IndexingDone) return;
        _scans[requestId] = scan with { IndexingDone = true };
        Update();
    }

    /// <summary>
    /// The folders as Home read them: held scans show as waiting, and a scan the hub hasn't told of yet (Home loaded
    /// first, or the hub isn't connected) shows from here, until a read no longer lists it. The hub's news wins.
    /// </summary>
    public void Folders(IReadOnlyList<MusicFolderDto> folders)
    {
        _held.Clear();
        foreach (var f in folders.Where(f => f.ScanHeld == true)) _held.Add(f.Id);
        _fromFolders = folders.Select(FolderScans.Shown).OfType<ScanJobProgress>()
            .Select(ScanProgress.From)
            .Where(s => !_scans.ContainsKey(s.RequestId) && !_ended.Contains(s.RequestId) && Shows(s))
            .ToDictionary(s => s.RequestId);
        Update();
    }

    /// <summary>Home has music and no longer reads the folders: nothing it read stays on the card.</summary>
    public void ForgetFolders()
    {
        if (_held.Count == 0 && _fromFolders.Count == 0) return;
        _held.Clear();
        _fromFolders = [];
        Update();
    }

    public void Clear()
    {
        _scans.Clear();
        _fromFolders = [];
        _held.Clear();
        Hide();
    }

    /// <summary>The hub's scans, and those only the folders listed.</summary>
    private IEnumerable<ScanProgress> All =>
        _scans.Values.Concat(_fromFolders.Values.Where(s => !_scans.ContainsKey(s.RequestId)));

    private static bool Shows(ScanProgress s) =>
        !s.FromFileWatcher && !s.IndexingDone
        && (s.Phase is null || s.Trigger == ScanTrigger.LibraryAdded || s.FilesFound > 0 || s is { Counted: true, ExpectedTracks: > 0 });

    private void Update()
    {
        // Counted, with nothing new: no card for it.
        var scans = All.ToList();
        if (_held.Count == 0 && !scans.Any(s => !s.IndexingDone && !(s.Counted && s.ExpectedTracks == 0)))
        {
            HideSoon(++_hiding).Forget();
            if (Line is null) return;
        }
        else _hiding++;
        var total = scans.Sum(s => s.ExpectedTracks);
        var done = Math.Min(total, scans.Sum(s => s.TracksAdded + s.TracksUpdated));
        var found = scans.Where(s => !s.Counted).Sum(s => s.FilesFound);
        var listing = scans.Any(s => s is { Counted: false, IndexingDone: false } && s.Phase != ScanPhase.Waiting);
        var waiting = _held.Count > 0 || scans.Any(s => s is { Phase: ScanPhase.Waiting, IndexingDone: false });
        Line = total > 0 ? $"Scanning · {done:N0} of {total:N0} tracks"
            : found > 0 ? $"Scanning · {found:N0} files found"
            : waiting && !listing ? "Waiting to scan"
            : "Scanning";
        HasTotal = total > 0;
        Fraction = total == 0 ? 0 : (double)done / total;
    }

    private async Task HideSoon(int hiding)
    {
        await Task.Delay(Linger);
        if (hiding == _hiding) Clear();
    }

    private void Hide()
    {
        _hiding++;
        Line = null;
        Fraction = 0;
        HasTotal = false;
    }
}
