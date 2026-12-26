using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>
/// Downloads (as iOS Downloads.swift): albums, playlists, artists and tracks kept on this computer to play
/// when the server can't be reached. Downloading creates a sync job on the server (POST /api/downloads/{scope}/{id}),
/// which plans each track at one quality and gives it a signed link. Files are &lt;Location&gt;/&lt;trackId&gt;.&lt;container&gt;;
/// the list is downloads.json in the app-data folder.
/// This is the window's side: it sends commands to the <see cref="DownloadWorker"/>, which owns the list and the files on
/// background threads, and answers from the newest <see cref="DownloadSnapshot"/>. It has no lock and does no work on the
/// disk. A command's task ends once its change is saved and can be read here.
/// Use it on the thread that created it (the UI thread in the app).
/// </summary>
public sealed partial class DownloadStore : ObservableObject
{
    /// <summary>
    /// The app's store, for converters that grey out what isn't on disk while offline. App sets it (view tests too):
    /// a shell alone leaves it, so a unit test's store on another thread never reaches the views.
    /// </summary>
    public static DownloadStore? Current { get; set; }

    private readonly SynchronizationContext? _window = SynchronizationContext.Current;
    private readonly DownloadWorker _worker;
    private readonly DownloadList _list;
    private readonly DownloadFiles _files;
    /// <summary>The newest snapshot the worker made, written by the worker.</summary>
    private volatile DownloadSnapshot _newest;
    /// <summary>1 while the window has been told to take it: a busy window takes only the newest.</summary>
    private int _told;
    /// <summary>What the window draws.</summary>
    private DownloadSnapshot _shown;

    /// <summary>Bumped on every change (and a few times a second while a file downloads); views re-read on it.</summary>
    [ObservableProperty] private int _version;
    /// <summary>Mirrors the shell: the server can't be reached, so only what's on disk plays.</summary>
    [ObservableProperty] private bool _offline;

    /// <summary>~/Music/Coral, or "Music" in the CORAL_DESKTOP_DATA folder when that's set.</summary>
    public static string DefaultLocation => AppData.Override is { } d ? Path.Combine(d, "Music") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic) is { Length: > 0 } music
            ? music : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music"), "Coral");

    /// <summary>How long downloading waits when the folder is away, before it looks again.</summary>
    internal static TimeSpan LocationRetry = TimeSpan.FromSeconds(30);

    public DownloadStore(Func<ICoralApi?> api, string? location = null, string? directory = null, HttpMessageHandler? handler = null)
        : this(api, location, new DownloadFiles(directory ?? AppData.Root), handler, TimeProvider.System)
    {
    }

    /// <summary>For tests: with their own disk and clock.</summary>
    internal DownloadStore(Func<ICoralApi?> api, string? location, DownloadFiles files, HttpMessageHandler? handler, TimeProvider time)
    {
        _files = files;
        // Read here, so what's downloaded is marked as the window shows. The worker reads the folder.
        _list = new DownloadList(location ?? DefaultLocation, files.Load());
        _shown = _newest = new DownloadSnapshot(_list, null);
        var http = new HttpClient(handler ?? new SocketsHttpHandler(), disposeHandler: handler is null) { Timeout = Timeout.InfiniteTimeSpan };
        // The library on this computer has no downloads: the list is another server's, and waits for it.
        Drags = new DragFiles(this, files, http);
        _worker = new DownloadWorker(_list, files, http, () => api() is { } a && !ThisComputer.IsBase(a.Base) ? a : null, Show, time);
    }

    /// <summary>For tests: how one file is deleted (<see cref="DownloadFiles.Delete"/>).</summary>
    internal Func<string, string?> DeleteFile { get => _files.DeleteFile; set => _files.DeleteFile = value; }
    /// <summary>For tests: the first wait before a file that couldn't be deleted is tried again.</summary>
    internal TimeSpan DeleteRetry { get => _list.DeleteRetry; set => _list.DeleteRetry = value; }

    // MARK: From the worker

    /// <summary>On a background thread.</summary>
    private void Show(DownloadSnapshot snapshot)
    {
        _newest = snapshot;
        if (_window is null) Take();
        else if (Interlocked.Exchange(ref _told, 1) == 0) _window.Post(_ => Take(), null);
    }

    private void Take()
    {
        // First, so a snapshot made from here on tells the window again.
        Interlocked.Exchange(ref _told, 0);
        var newest = _newest;
        if (ReferenceEquals(_shown, newest)) return;
        _shown = newest;
        Version++;
    }

    /// <summary>What a command changed can be read once it is awaited.</summary>
    private async Task Taken(Task command)
    {
        await command;
        Take();
    }

    private async Task<T> Taken<T>(Task<T> command)
    {
        var result = await command;
        Take();
        return result;
    }

    partial void OnVersionChanged(int value)
    {
        OnPropertyChanged(nameof(Busy));
        OnPropertyChanged(nameof(OverallFraction));
        OnPropertyChanged(nameof(FetchFraction));
    }

    // MARK: What there is

    /// <summary>The downloads, newest first.</summary>
    public IReadOnlyList<DownloadItem> Items => _shown.Items;
    /// <summary>Whose downloads these are; null when nobody is known to own them.</summary>
    public DownloadOwner? Owner => _shown.Owner;
    /// <summary>The folder the music goes to (Downloads › Location).</summary>
    public string Location => _shown.Location;
    /// <summary>
    /// Why downloads can't be saved in <see cref="Location"/> right now (an unplugged drive, no permission), or null.
    /// Downloading waits until it's fixed; the list and the files already there are kept.
    /// </summary>
    public string? LocationProblem => _shown.LocationProblem;
    /// <summary>The folder a Change couldn't use, until the next Change (kept here, so it outlives the page).</summary>
    public string? Refused => _shown.Refused;
    /// <summary>The drive of <see cref="Location"/>; null when nobody can tell.</summary>
    public DriveSpace? Space => _shown.Space;

    /// <summary>The track downloading now.</summary>
    public Guid? Fetching => _shown.Running?.Id;
    /// <summary>Bytes of the file downloading now.</summary>
    public long Written => _shown.Running?.Written ?? 0;
    /// <summary>Bytes per second, averaged over the file downloading now.</summary>
    public double Speed => _shown.Running?.Speed ?? 0;
    /// <summary>The track downloading now, 0...1 (its row's ring).</summary>
    public double FetchFraction => _shown.Running is { Size: > 0 and var size, Written: var written } ? Math.Min(1, (double)written / size) : 0;

    /// <summary>The downloaded file of a track, from any download that has it.</summary>
    public string? Local(Guid trackId) => _shown.Local(trackId);

    /// <summary>The files for dragging tracks into other apps.</summary>
    internal DragFiles Drags { get; }

    /// <summary>
    /// The downloaded file of a track when every download that has the track is at original quality. It can still be the
    /// converted copy of a download that was removed: its size and time tell.
    /// </summary>
    internal LocalOriginal? Original(Guid trackId)
    {
        var holders = Items.Where(i => i.Entries.Any(e => e.Track.Id == trackId)).ToList();
        return Local(trackId) is { } path && holders.All(i => i.Quality == "original")
            ? new LocalOriginal(path, holders.SelectMany(i => i.Entries)
                .Where(e => e.Track.Id == trackId && e is { FileName: not null, FileModifiedAt: not null }).ToList()) : null;
    }

    /// <summary>Every track on disk.</summary>
    public IReadOnlyList<SimpleTrackDto> LocalTracks() => _shown.LocalTracks;

    /// <summary>The tracks on disk that match a search, by the server's rule.</summary>
    public IReadOnlyList<SimpleTrackDto> Find(string search) => _shown.Find(search);

    /// <summary>
    /// Offline: whether anything of an album, artist, playlist or track is on disk (else it greys and won't play).
    /// </summary>
    public bool HasLocal(DownloadScope scope, Guid id) => _shown.HasLocal(scope, id);

    public DownloadItem? Find(DownloadScope scope, Guid id) => _shown.Find(scope, id);

    /// <summary>The download circle: ↓, the ring with a stop square, or ✓.</summary>
    public DownloadState State(DownloadScope scope, Guid id) =>
        Find(scope, id) is not { } item ? DownloadState.None : Progress(item).Complete ? DownloadState.Downloaded : DownloadState.Downloading;

    /// <summary>A track row's mark: ↓ once on disk, a ring while it downloads now.</summary>
    public DownloadState TrackState(Guid trackId) =>
        Local(trackId) is not null ? DownloadState.Downloaded : Fetching == trackId ? DownloadState.Downloading : DownloadState.None;

    public DownloadProgress Progress(DownloadItem item) => _shown.Progress(item);

    /// <summary>Not finished yet, oldest first: the first one is downloading, the rest wait.</summary>
    public IReadOnlyList<DownloadItem> Downloading => _shown.Downloading;
    public IReadOnlyList<DownloadItem> Done => _shown.Done;
    public bool Busy => _shown.Busy;
    /// <summary>The ring in the sidebar: everything waiting, by bytes.</summary>
    public double OverallFraction => _shown.OverallFraction;
    /// <summary>The server's sizes; a transcode's size is known only once it's on disk.</summary>
    public long Size(DownloadItem item) => _shown.Size(item);
    /// <summary>Bytes the music takes on disk (the storage card's Coral).</summary>
    public long BytesOnDisk => _shown.BytesOnDisk;

    /// <summary>Seconds left for one download at the current speed; null until there's a speed.</summary>
    public double? SecondsLeft(DownloadItem item)
    {
        var p = Progress(item);
        return Speed > 0 && p.BytesTotal > 0 ? (p.BytesTotal - p.BytesDone) / Speed : null;
    }

    // MARK: Commands

    /// <summary>Starts (or restarts) a download; the server plans it, then the worker fetches the files.</summary>
    public Task Download(DownloadItem item) => Taken(_worker.Download(item));

    /// <summary>The stop square: stops a download, keeping the tracks already done. With none done it goes away.</summary>
    public Task Stop(string key) => Taken(_worker.Stop(key));

    /// <summary>Remove download: the entry, and the files no other download needs. The task ends when they were deleted.</summary>
    public Task Remove(string key) => Taken(_worker.Remove(key));

    /// <summary>A track's Remove download: off this computer, from every download that has it.</summary>
    public Task RemoveTrack(Guid trackId) => Taken(_worker.RemoveTrack(trackId));

    /// <summary>Remove all downloads (after the confirmation).</summary>
    public Task RemoveAll() => Taken(_worker.RemoveAll());

    /// <summary>
    /// Sign out: every download goes, the finished and the running ones, and their list. The list is empty when this ends;
    /// the worker deletes the files. A start after Coral closed goes on with them.
    /// </summary>
    public Task<ClearResult> Clear() => Taken(_worker.Clear(next: null));

    /// <summary>
    /// An account signed in: another one than the last never sees the last one's downloads, which go as in <see cref="Clear"/>.
    /// </summary>
    /// <returns>Why the last account's downloads are still here (this account can't sign in then), or null.</returns>
    public Task<string?> SignedIn(Guid id, string name) => Taken(_worker.SignedIn(new DownloadOwner(id, name)));

    /// <summary>A saved session opened: its downloads get their owner when an earlier version saved none.</summary>
    public Task Restored(string name) =>
        // Nearly every start: nothing to write, so Home opens at once.
        Owner is not null ? Task.CompletedTask : Taken(_worker.Own(owner => owner ?? new DownloadOwner(null, name)));

    /// <summary>The server said who is signed in: the id, when only the name was known.</summary>
    public Task Identified(Guid id) => Taken(_worker.Own(owner => owner is { Id: null } known ? known with { Id = id } : null));

    /// <summary>
    /// Location → Change…: downloads go to the new folder from now on. The files already downloaded move there in the
    /// background, and play from where they are.
    /// </summary>
    /// <returns>Why the folder can't be used (nothing changes then), or null.</returns>
    public Task<string?> MoveTo(string folder) => Taken(_worker.MoveTo(folder));

    /// <summary>A track's file, asked of the worker: a moment ago it can have moved.</summary>
    public async Task<string?> FindFile(Guid trackId)
    {
        await Look();
        return Local(trackId);
    }

    /// <summary>Picks up where the app left off (signed in, or the server is back).</summary>
    public Task Resume() => Taken(_worker.Resume());

    /// <summary>Checks the folder, and shows it when that changes.</summary>
    internal Task<bool> CheckLocation() => Taken(_worker.CheckLocation());

    /// <summary>Reads the free space again.</summary>
    internal Task Look() => Taken(_worker.Look());

    /// <summary>Coral closes: a command sent a moment ago (Remove) is still saved.</summary>
    public void Close()
    {
        Drags.Close(TimeSpan.FromSeconds(1));
        _worker.Close(TimeSpan.FromSeconds(1));
    }

    partial void OnOfflineChanged(bool value)
    {
        Taken(_worker.SetOffline(value)).Forget();
        Version++;
    }
}
