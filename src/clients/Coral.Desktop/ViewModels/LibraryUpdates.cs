using Coral.Desktop.Playback;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>The library changed on the server (new tags, new files): the open page shows it, in place.</summary>
public sealed partial class ShellViewModel
{
    private ILibraryHub? _library;
    private CancellationTokenSource _libraryStop = new();

    /// <summary>Goes up with each change of the library. A page loaded under an older one loads again when it shows.</summary>
    internal int LibraryVersion { get; private set; }

    private LibraryScans? _scans;

    /// <summary>Home's scan card.</summary>
    public LibraryScans Scans => _scans ??= WithHome(new LibraryScans());

    private LibraryScans WithHome(LibraryScans scans)
    {
        scans.LineShown += () => (CurrentPage as HomePageViewModel)?.ScanCardChanged();
        return scans;
    }

    /// <summary>The time, for how fresh a page is; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    internal async Task ListenToLibrary(ILibraryHub hub)
    {
        var ui = SynchronizationContext.Current;
        await StopListening();
        _library = hub;
        var stop = _libraryStop = new CancellationTokenSource();
        try
        {
            await hub.Start(new LibraryEvents(this, ui, stop.Token), stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task StopListening()
    {
        Scans.Clear();
        await _libraryStop.CancelAsync();
        if (_library is not { } hub) return;
        _library = null;
        await hub.DisposeAsync();
    }

    /// <summary>The hub's events on the UI thread, until the hub is left.</summary>
    private sealed class LibraryEvents(ShellViewModel shell, SynchronizationContext? ui, CancellationToken stop) : ILibraryHubEvents
    {
        public void LibraryChanged() => OnUi(shell.LibraryChanged);
        public void ScansRunning(IReadOnlyList<ScanProgress> scans) => OnUi(() =>
        {
            shell.Scans.Running(scans);
            shell.ScanHeard();
        });
        public void ScanMoved(ScanProgress scan) => OnUi(() => shell.ScanMoved(scan));
        public void ScanEnded(Guid requestId) => OnUi(() =>
        {
            shell.Scans.Ended(requestId);
            shell.ScanHeard();
        });

        public void MixChanged(Guid trackId) => OnUi(() => shell.MixChanged(trackId).Forget());
        public void MixMoved(Guid trackId, Api.MixProgressDto progress) => OnUi(() => shell.MixMoved(trackId, progress));

        private void OnUi(Action action)
        {
            if (ui is null) Run();
            else ui.Post(_ => Run(), null);

            void Run()
            {
                if (!stop.IsCancellationRequested) Guard.Attempt(action, "a message from the library hub");
            }
        }
    }

    /// <summary>A scan saved its changes: the open page and the sidebar show them now, other pages when they show again.</summary>
    internal void LibraryChanged()
    {
        if (Api is null) return;
        LibraryVersion++;
        if (Offline) return;
        CurrentPage?.EnsureLoaded().Forget();
        LoadSidebar().Forget();
        RefreshQueue().Forget();
        // New long tracks to offer, or a tracklist changed while the hub was down
        LoadMixes().Forget();
    }

    /// <summary>
    /// The queue's tracks with their new tags, in the player bar, Now playing, the Queue page and the system's media
    /// controls. While another device plays, that device does this, and its queue comes here.
    /// </summary>
    private async Task RefreshQueue()
    {
        if (Player.Remote is not null || Player.Queue.Count == 0) return;
        var version = LibraryVersion;
        var tracks = await Api!.ReadTracks(Player.Queue.Select(q => q.Track.Id).Distinct().ToList());
        if (version == LibraryVersion && Player.Remote is null) Player.ShowNew(tracks);
    }

    /// <summary>How often Home asks again while a large scan saves its tracks in batches.</summary>
    private static readonly TimeSpan BatchRefresh = TimeSpan.FromSeconds(3);
    private int _batches;

    /// <summary>
    /// The scan card moves on. A saved batch shows its albums on Home, and an idle Home reads the analysis status again;
    /// other pages wait for the scan's end.
    /// </summary>
    internal void ScanMoved(ScanProgress scan)
    {
        Scans.Moved(scan);
        ScanHeard();
        if (scan.BatchesSaved > 0 || scan.IndexingDone) (CurrentPage as HomePageViewModel)?.ScanSaved();
        if (scan.BatchesSaved == 0 || scan.IndexingDone) return;
        var batch = HashCode.Combine(scan.RequestId, scan.BatchesSaved);
        if (batch == _batches || CurrentPage is not HomePageViewModel home || home.Age < BatchRefresh) return;
        _batches = batch;
        home.Refresh().Forget();
    }

    /// <summary>The hub told of a scan: the open folder rows (Settings › Music folders) follow it.</summary>
    private void ScanHeard()
    {
        (CurrentPage as MusicFoldersPageViewModel)?.ScanHeard();
    }

    /// <summary>Back at the window after some time: the open page asks again, for whatever changed unheard.</summary>
    public void WindowFocused()
    {
        if (CurrentPage is not { ShowsLibrary: true, IsFresh: false } page) return;
        page.Refresh().Forget();
    }
}
