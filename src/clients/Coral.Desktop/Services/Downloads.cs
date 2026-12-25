using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

public enum DownloadScope { Track, Album, Artist, Playlist }

public enum DownloadState { None, Downloading, Downloaded }

/// <summary>What New downloads (Downloads page) is set to.</summary>
public enum DownloadQuality { Ask, Original, Aac320 }

/// <summary>One track of a download, as the server's sync job planned it.</summary>
/// <param name="Status">The server's status: Ready, Queued, Transcoding, Failed or Unavailable.</param>
/// <param name="Link">A signed link; while the track transcodes, the server holds the request until it's ready.</param>
/// <param name="SearchText">What the server's search finds the track by. Null: no answer from its server yet. Empty: the server has none.</param>
public sealed record DownloadEntry(SimpleTrackDto Track, string? Container = null, long? Size = null, string Status = "Queued",
    string? Link = null, string? Error = null, string? SearchText = null);

/// <summary>An album, playlist, artist or track kept on this computer.</summary>
/// <param name="Kind">"Album", "EP", "Single", "Playlist", "Artist", "Track": the Downloads row's subtitle starts with it.</param>
/// <param name="Art">Album ids for the row's art: one cover, or a playlist's mosaic. Artists show the person tile.</param>
/// <param name="Quality">"original" or "aac:320".</param>
public sealed record DownloadItem(DownloadScope Scope, Guid ScopeId, string Title, string Kind, IReadOnlyList<Guid> Art,
    string Quality, Guid? JobId, IReadOnlyList<DownloadEntry> Entries, DateTimeOffset Added)
{
    public string Key => $"{Scope}:{ScopeId}";
}

/// <param name="Problem">Why nothing was deleted and the list is as it was; null when it is cleared.</param>
/// <param name="JobsCancelled">Ends when the server's jobs are cancelled, also one that is still being made.</param>
public sealed record ClearResult(string? Problem, Task JobsCancelled);

/// <summary>How far one download has got.</summary>
public sealed record DownloadProgress(int Done, int Total, long BytesDone, long BytesTotal, int Failed)
{
    public bool Complete => Total > 0 && Done == Total;
    public double Fraction => BytesTotal > 0 ? Math.Min(1, (double)BytesDone / BytesTotal) : Total > 0 ? (double)Done / Total : 0;
}

/// <summary>Whose downloads they are.</summary>
/// <param name="Id">The server's id of the user, the same at every address of the server. Null until the server says it
/// (a session from before owners were saved).</param>
public sealed record DownloadOwner(Guid? Id, string Name);

/// <summary>The index saved next to the session.</summary>
/// <param name="Items">The downloads, newest first.</param>
/// <param name="Deleting">Files that still have to be deleted (full paths). A start goes on with them.</param>
/// <param name="Owner">Null: nobody signed in since they were deleted, or a version before owners were saved.</param>
internal sealed record DownloadIndex(IReadOnlyList<DownloadItem> Items, IReadOnlyList<string>? Deleting = null, DownloadOwner? Owner = null);

/// <summary>
/// Downloads (as iOS Downloads.swift): albums, playlists, artists and tracks kept on this computer to play
/// when the server can't be reached. Downloading creates a sync job on the server (POST /api/downloads/{scope}/{id}),
/// which plans each track at one quality and gives it a signed link. One worker fetches the missing files, one at a
/// time, oldest download first; a <see cref="Channel{T}"/> wakes it when there's new work. The same worker deletes the
/// files that have to go, so a delete never meets a download. Files are
/// &lt;Location&gt;/&lt;trackId&gt;.&lt;container&gt;; the list is downloads.json in the app-data folder.
/// Everything runs on the thread that created the store (the UI thread in the app).
/// </summary>
public sealed partial class DownloadStore : ObservableObject
{
    /// <summary>
    /// The app's store, for converters that grey out what isn't on disk while offline. App sets it (view tests too):
    /// a shell alone leaves it, so a unit test's store on another thread never reaches the views.
    /// </summary>
    public static DownloadStore? Current { get; set; }

    private readonly Func<ICoralApi?> _api;
    private readonly string _index;
    private readonly HttpClient _http;
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private List<DownloadItem> _items = [];
    private Dictionary<Guid, string>? _local;
    private readonly HashSet<string> _failed = [];
    private CancellationTokenSource? _current;
    private string? _currentKey;
    private long _lastNotify;
    /// <summary>
    /// Files that have to go (full paths), saved with the list. Until one is gone it doesn't count as downloaded, and
    /// nothing is written to its path.
    /// </summary>
    private readonly HashSet<string> _deleting = [];
    /// <summary>The file of <see cref="_deleting"/> that is being deleted off the window's thread.</summary>
    private string? _deletingNow;
    /// <summary>The worker looks at <see cref="_deleting"/> before its next download.</summary>
    private bool _deleteDue;
    private bool _deleteWaits;
    private bool _deleteFailedBefore;
    /// <summary>Goes up when the list is cleared: an answer the server gives after that is about a list that is gone.</summary>
    private int _cleared;
    /// <summary>Requests that make a job on the server. Sign out waits for them, to cancel the job.</summary>
    private readonly HashSet<Task> _asking = [];

    /// <summary>Bumped on every change (and a few times a second while a file downloads); views re-read on it.</summary>
    [ObservableProperty] private int _version;
    /// <summary>Mirrors the shell: the server can't be reached, so only what's on disk plays.</summary>
    [ObservableProperty] private bool _offline;

    /// <summary>The folder the music goes to (Downloads › Location).</summary>
    public string Location { get; private set; }
    /// <summary>Bytes of the file downloading now.</summary>
    public long Written { get; private set; }
    /// <summary>The track downloading now.</summary>
    public Guid? Fetching { get; private set; }
    /// <summary>Bytes per second, averaged over the file downloading now.</summary>
    public double Speed { get; private set; }

    public IReadOnlyList<DownloadItem> Items => _items;

    /// <summary>Whose downloads these are; null when nobody is known to own them.</summary>
    public DownloadOwner? Owner { get; private set; }

    /// <summary>For tests: how one file is deleted (<see cref="DownloadFiles.Delete"/>).</summary>
    internal Func<string, string?> DeleteFile { get; set; } = DownloadFiles.Delete;
    /// <summary>The first wait before a file that couldn't be deleted is tried again; then <see cref="LocationRetry"/>.</summary>
    internal TimeSpan DeleteRetry { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>~/Music/Coral, or "Music" in the CORAL_DESKTOP_DATA folder when that's set.</summary>
    public static string DefaultLocation => AppData.Override is { } d ? Path.Combine(d, "Music") :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic) is { Length: > 0 } music
            ? music : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music"), "Coral");

    public DownloadStore(Func<ICoralApi?> api, string? location = null, string? directory = null, HttpMessageHandler? handler = null)
    {
        // The library on this computer has no downloads: the list is another server's, and waits for it.
        _api = () => api() is { } a && !ThisComputer.IsBase(a.Base) ? a : null;
        Location = location ?? DefaultLocation;
        _index = Path.Combine(directory ?? AppData.Root, "downloads.json");
        _http = new HttpClient(handler ?? new SocketsHttpHandler(), disposeHandler: handler is null) { Timeout = Timeout.InfiniteTimeSpan };
        Load();
        Work().Forget();
        if (_deleteDue) Wake();
    }

    // MARK: Index

    private void Load()
    {
        try
        {
            if (!File.Exists(_index) || JsonSerializer.Deserialize<DownloadIndex>(File.ReadAllText(_index), CoralApi.Json) is not { } index) return;
            _items = index.Items.Select(i => i with { Entries = i.Entries.Select(Checked).ToList() }).ToList();
            _deleting.UnionWith(index.Deleting ?? []);
            _deleteDue = _deleting.Count > 0;
            Owner = index.Owner;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Downloads] couldn't read the index: {e.Message}");
        }
    }

    /// <returns>Why the list couldn't be saved, or null.</returns>
    private string? Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_index)!);
            // Written beside it, then moved into place: closing Coral during the write leaves the old list, never half a one.
            var next = _index + ".tmp";
            File.WriteAllText(next, JsonSerializer.Serialize(new DownloadIndex(_items, _deleting.ToList(), Owner), CoralApi.Json));
            File.Move(next, _index, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Downloads] couldn't save the index: {e.Message}");
            return e is IOException io && VelopackUpdater.IsDiskFull(io) ? "This computer is out of space." : e.Message;
        }
    }

    private void Changed(bool save = true)
    {
        _local = null;
        if (save) Save();
        Version++;
    }

    // MARK: Files

    private string FileOf(DownloadEntry e) => Path.Combine(Location, $"{e.Track.Id}.{e.Container ?? "audio"}");

    private static string PartOf(string file) => file + ".part";

    /// <summary>An entry whose container could lead out of the folder never downloads, and names no file.</summary>
    private static DownloadEntry Checked(DownloadEntry e) => DownloadFiles.IsContainer(e.Container)
        ? e : e with { Container = null, Status = "Failed", Error = "The server sent a bad file type." };

    /// <summary>The names in the folder; null when it can't be read (an unplugged drive, no permission).</summary>
    private HashSet<string>? Listing()
    {
        try
        {
            if (Directory.Exists(Location)) return Directory.EnumerateFiles(Location).ToHashSet();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Downloads] can't read {Location}: {e.Message}");
        }
        return null;
    }

    private bool IsGoing(string file) => _deleting.Count > 0 && _deleting.Contains(Path.GetFullPath(file));

    /// <summary>The downloaded file of a track, from any download that has it.</summary>
    public string? Local(Guid trackId)
    {
        if (_local is null)
        {
            // One listing of the folder. When it can't be read (an unplugged drive, no permission), what was on disk
            // stays on disk: finished downloads don't turn back into downloads.
            if (Listing() is not { } files)
            {
                // The folder is away: what downloads.json records as saved, and what was last seen there.
                var index = new Dictionary<Guid, string>((_known ?? []).Where(k => !IsGoing(k.Value)));
                foreach (var e in _items.SelectMany(i => i.Entries).Where(e => e.Status == Downloaded && !IsGoing(FileOf(e))))
                    index.TryAdd(e.Track.Id, FileOf(e));
                _local = index;
            }
            else
            {
                var index = new Dictionary<Guid, string>();
                foreach (var e in _items.SelectMany(i => i.Entries))
                    if (!index.ContainsKey(e.Track.Id) && FileOf(e) is var f && files.Contains(f) && !IsGoing(f)) index[e.Track.Id] = f;
                _local = index;
                _known = index;
            }
        }
        return _local.GetValueOrDefault(trackId);
    }

    /// <summary>The last index read from a folder that could be listed.</summary>
    private Dictionary<Guid, string>? _known;

    public bool IsOnDisk(DownloadEntry e) => Local(e.Track.Id) == FileOf(e);

    /// <summary>Every track on disk.</summary>
    public IEnumerable<SimpleTrackDto> LocalTracks() =>
        _items.SelectMany(i => i.Entries).Where(e => Local(e.Track.Id) is not null).DistinctBy(e => e.Track.Id).Select(e => e.Track);

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex Word();

    /// <summary>A text's words as search compares them: lower case, without accents.</summary>
    private static List<string> Words(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return Word().Matches(plain.ToString()).Select(m => m.Value).ToList();
    }

    /// <summary>
    /// The tracks on disk that match a search, by the server's rule: each word of the search starts a word of the
    /// track's search text. A track with no saved search text matches on its title, artists, album and genres.
    /// </summary>
    public IReadOnlyList<SimpleTrackDto> Find(string search)
    {
        var asked = Words(search);
        if (asked.Count == 0) return [];
        return _items.SelectMany(i => i.Entries).Where(e => Local(e.Track.Id) is not null)
            .GroupBy(e => e.Track.Id)
            // Two downloads can hold a track, and only one of them its search text.
            .Select(g => g.FirstOrDefault(e => !string.IsNullOrEmpty(e.SearchText)) ?? g.First())
            .Where(e =>
            {
                var words = Words(string.IsNullOrEmpty(e.SearchText) ? OwnText(e.Track) : e.SearchText);
                return asked.All(a => words.Any(w => w.StartsWith(a, StringComparison.Ordinal)));
            })
            .Select(e => e.Track).ToList();
    }

    private static string OwnText(SimpleTrackDto t) =>
        string.Join(' ', [t.Title, t.Album.Name, .. t.Artists.Select(a => a.Name), .. t.Genres.Select(g => g.Name), t.Genre?.Name ?? ""]);

    /// <summary>
    /// Downloads from before search texts were saved: asks the server for them, until it answers. A job at original
    /// quality plans the tracks without transcoding, and goes again. With no server, the next start or reconnect asks.
    /// </summary>
    private async Task FillSearchTexts()
    {
        if (_filling) return;
        _filling = true;
        var cleared = _cleared;
        try
        {
            // An item with no job is planned now (Resume), which brings the texts.
            foreach (var item in _items.Where(i => i.JobId is not null && i.Entries.Any(e => e.SearchText is null)).ToList())
            {
                if (Offline || cleared != _cleared || _api() is not { } api) return;
                Dictionary<Guid, string> texts = [];
                try
                {
                    var job = await api.Sync(item.Scope, item.ScopeId, "original");
                    foreach (var t in job.Tracks) texts[t.Track.Id] = t.SearchText;
                    await Cancel(api, job.Id);
                    if (cleared != _cleared) return;
                }
                catch (CoralApiException e)
                {
                    Console.Error.WriteLine($"[Downloads] search texts of {item.Title}: {e.Message}");
                    if (e.Unreachable) return;
                    // Also a 404: the downloads are one list for every library, so this can be another library's server.
                    // The text stays null, and the next start or reconnect asks again.
                    continue;
                }
                var k = _items.FindIndex(i => i.Key == item.Key);
                if (k < 0) continue;
                _items[k] = _items[k] with
                {
                    Entries = _items[k].Entries.Select(e => e.SearchText is null ? e with { SearchText = texts.GetValueOrDefault(e.Track.Id, "") } : e).ToList(),
                };
                Save();
            }
        }
        finally
        {
            _filling = false;
        }
    }

    private bool _filling;

    /// <summary>
    /// Offline: whether anything of an album, artist, playlist or track is on disk (else it greys and won't play).
    /// </summary>
    public bool HasLocal(DownloadScope scope, Guid id) => scope switch
    {
        DownloadScope.Track => Local(id) is not null,
        DownloadScope.Album => LocalTracks().Any(t => t.Album.Id == id),
        DownloadScope.Artist => LocalTracks().Any(t => t.Artists.Any(a => a.Id == id)),
        _ => Find(scope, id) is { } item && item.Entries.Any(IsOnDisk),
    };

    public DownloadItem? Find(DownloadScope scope, Guid id) => _items.FirstOrDefault(i => i.Scope == scope && i.ScopeId == id);

    /// <summary>The download circle: ↓, the ring with a stop square, or ✓.</summary>
    public DownloadState State(DownloadScope scope, Guid id) =>
        Find(scope, id) is not { } item ? DownloadState.None : Progress(item).Complete ? DownloadState.Downloaded : DownloadState.Downloading;

    /// <summary>A track row's mark: ↓ once on disk, a ring while it downloads now.</summary>
    public DownloadState TrackState(Guid trackId) =>
        Local(trackId) is not null ? DownloadState.Downloaded : Fetching == trackId ? DownloadState.Downloading : DownloadState.None;

    // MARK: Progress

    public DownloadProgress Progress(DownloadItem item)
    {
        int done = 0, failed = 0;
        long bytesDone = 0, bytesTotal = 0;
        foreach (var e in item.Entries)
        {
            bytesTotal += e.Size ?? 0;
            if (IsOnDisk(e))
            {
                done++;
                bytesDone += e.Size ?? 0;
                continue;
            }
            if (Fetching == e.Track.Id) bytesDone += Written;
            if (e.Status is "Failed" or "Unavailable" || e.Error is not null) failed++;
        }
        return new DownloadProgress(done, item.Entries.Count, bytesDone, bytesTotal, failed);
    }

    /// <summary>Not finished yet, oldest first: the first one is downloading, the rest wait.</summary>
    public IReadOnlyList<DownloadItem> Downloading => _items.Where(i => !Progress(i).Complete).Reverse().ToList();

    public IReadOnlyList<DownloadItem> Done => _items.Where(i => Progress(i).Complete).ToList();

    public bool Busy => _items.Any(i => !Progress(i).Complete && !_failed.Contains(i.Key));

    /// <summary>The ring in the sidebar: everything waiting, by bytes.</summary>
    public double OverallFraction
    {
        get
        {
            var all = Downloading.Select(Progress).ToList();
            long done = all.Sum(p => p.BytesDone), total = all.Sum(p => p.BytesTotal);
            return total > 0 ? (double)done / total : all.Count > 0 ? all.Average(p => p.Fraction) : 0;
        }
    }

    /// <summary>The server's sizes; a transcode's size is known only once it's on disk (else rows read 0 KB).</summary>
    public long Size(DownloadItem item) => item.Entries.Sum(e => e.Size ?? (IsOnDisk(e) ? FileLength(FileOf(e)) : 0));

    private static long FileLength(string path)
    {
        try { return new FileInfo(path) is { Exists: true } f ? f.Length : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Downloads] size of {path}: {e.Message}"); return 0; }
    }

    /// <summary>Bytes the music takes on disk (the storage card's Coral).</summary>
    public long BytesOnDisk => _items.SelectMany(i => i.Entries).Where(IsOnDisk).DistinctBy(e => e.Track.Id)
        .Sum(e => FileLength(FileOf(e)) is > 0 and var n ? n : e.Size ?? 0); // the server's size while the folder is away

    /// <summary>Seconds left for one download at the current speed; null until there's a speed.</summary>
    public double? SecondsLeft(DownloadItem item)
    {
        var p = Progress(item);
        return Speed > 0 && p.BytesTotal > 0 ? (p.BytesTotal - p.BytesDone) / Speed : null;
    }

    // MARK: Actions

    /// <summary>Starts (or restarts) a download; the server plans it, then the worker fetches the files.</summary>
    public void Download(DownloadItem item)
    {
        _items.RemoveAll(i => i.Key == item.Key);
        _items.Insert(0, item);
        _failed.Remove(item.Key);
        Changed();
        Asking(Plan(item.Key)).Forget();
    }

    /// <summary>
    /// The stop square: stops a download, keeping the tracks already done. With none done it goes away.
    /// </summary>
    public void Stop(string key)
    {
        var k = _items.FindIndex(i => i.Key == key);
        if (k < 0) return;
        var item = _items[k];
        if (_currentKey == key) _current?.Cancel();
        var kept = item.Entries.Where(IsOnDisk).ToList();
        if (kept.Count == 0) _items.RemoveAt(k);
        else _items[k] = item with { Entries = kept };
        Cancel(item.JobId);
        Changed();
    }

    /// <summary>Remove download: the files no other download needs, and the entry.</summary>
    public void Remove(string key)
    {
        if (_items.FirstOrDefault(i => i.Key == key) is not { } item) return;
        if (_currentKey == key) _current?.Cancel();
        var others = _items.Where(i => i.Key != key).SelectMany(i => i.Entries).Select(e => e.Track.Id).ToHashSet();
        foreach (var e in item.Entries.Where(e => !others.Contains(e.Track.Id))) Delete(FileOf(e));
        _items.Remove(item);
        _failed.Remove(key);
        Cancel(item.JobId);
        Changed();
    }

    /// <summary>A track's Remove download: off this computer, from every download that has it.</summary>
    public void RemoveTrack(Guid trackId)
    {
        if (Fetching == trackId) _current?.Cancel();
        for (var k = _items.Count - 1; k >= 0; k--)
        {
            var item = _items[k];
            foreach (var e in item.Entries.Where(e => e.Track.Id == trackId)) Delete(FileOf(e));
            var left = item.Entries.Where(e => e.Track.Id != trackId).ToList();
            if (left.Count == item.Entries.Count) continue;
            if (left.Count == 0) _items.RemoveAt(k);
            else _items[k] = item with { Entries = left };
        }
        Changed();
    }

    /// <summary>Remove all downloads (after the confirmation).</summary>
    public void RemoveAll()
    {
        foreach (var key in _items.Select(i => i.Key).ToList()) Remove(key);
    }

    /// <summary>
    /// Sign out, and another account that signs in: every download goes, the finished and the running ones, and their
    /// list. The list is empty at once; the worker deletes the files. A start after Coral closed goes on with them.
    /// </summary>
    /// <param name="next">Whose downloads come next.</param>
    public ClearResult Clear(DownloadOwner? next = null)
    {
        var here = Listing();
        List<string> files = [];
        foreach (var e in _items.SelectMany(i => i.Entries))
        {
            var file = FileOf(e);
            // The running download can still land. With the folder away, the files recorded as saved are in it.
            if (e.Status == Downloaded || Fetching == e.Track.Id || here?.Contains(file) == true) files.Add(Path.GetFullPath(file));
            if (Fetching == e.Track.Id || here?.Contains(PartOf(file)) == true) files.Add(Path.GetFullPath(PartOf(file)));
        }
        var items = _items;
        var owner = Owner;
        files.RemoveAll(_deleting.Contains);
        _deleting.UnionWith(files);
        _items = [];
        Owner = next;
        // Written down first: files that no saved list names would stay on the disk for good after a restart.
        if (Save() is { } problem && items.Count > 0)
        {
            _deleting.ExceptWith(files);
            _items = items;
            Owner = owner;
            return new ClearResult(problem, Task.CompletedTask);
        }
        _cleared++;
        _current?.Cancel();
        _failed.Clear();
        _known = null;
        _deleteDue = true;
        _deleteFailedBefore = false;
        var api = Offline ? null : _api();
        var ended = api is null ? [] : items.Select(i => i.JobId).OfType<Guid>().Select(job => Cancel(api, job)).Concat(_asking).ToArray();
        Changed(save: false);
        Wake();
        return new ClearResult(null, Task.WhenAll(ended));
    }

    /// <summary>
    /// An account signed in: another one than the last never sees the last one's downloads. By the server's user id, or
    /// by name while no id was saved. With no owner saved nobody can tell whose they are, and they stay.
    /// </summary>
    /// <returns>Why the last account's downloads are still here (this account can't sign in then), or null.</returns>
    public string? SignedIn(Guid id, string name)
    {
        var owner = new DownloadOwner(id, name);
        if (Owner is { } last && (last.Id is { } lastId ? lastId != id : last.Name != name)) return Clear(owner).Problem;
        Own(owner);
        return null;
    }

    /// <summary>A saved session opened: its downloads get their owner when an earlier version saved none.</summary>
    public void Restored(string name) => Own(Owner ?? new DownloadOwner(null, name));

    /// <summary>The server said who is signed in: the id, when only the name was known.</summary>
    public void Identified(Guid id)
    {
        if (Owner is { Id: null } known) Own(known with { Id = id });
    }

    private void Own(DownloadOwner owner)
    {
        if (Owner == owner) return;
        Owner = owner;
        Save();
    }

    /// <summary>Location → Change…: moves the files already downloaded into the new folder.</summary>
    /// <returns>Why the folder can't be used (nothing changes then), or null once moved.</returns>
    public string? MoveTo(string folder)
    {
        if (Path.GetFullPath(folder) == Path.GetFullPath(Location))
        {
            Refused = null;
            Changed(save: false);
            return null;
        }
        if (Unwritable(folder) is { } problem)
        {
            Console.Error.WriteLine($"[Downloads] can't use {folder}: {problem}");
            Refused = folder;
            Changed(save: false);
            return problem;
        }
        Refused = null;
        _current?.Cancel();
        var moving = _items.SelectMany(i => i.Entries).Where(IsOnDisk).Select(FileOf).Distinct().ToList();
        string Target(string from) => Path.GetFullPath(Path.Combine(folder, Path.GetFileName(from)));
        // An older file there still has to go: the new one takes its path, which leaves the saved list first. So no
        // later try, also after a restart, deletes the new file.
        var taken = moving.Select(Target).Where(to => _deleting.Contains(to) && to != _deletingNow).ToHashSet();
        _deleting.ExceptWith(taken);
        if (taken.Count > 0 && Save() is not null) _deleting.UnionWith(taken);
        foreach (var from in moving)
        {
            var to = Target(from);
            // Being deleted at this moment: the track downloads again.
            if (_deleting.Contains(to))
            {
                DeleteLater(from);
                continue;
            }
            try { File.Move(from, to, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // That track downloads again into the new folder, and the old file goes when it can.
                Console.Error.WriteLine($"[Downloads] couldn't move {from}: {ex.Message}");
                DeleteLater(from);
                if (taken.Contains(to)) DeleteLater(to);
            }
        }
        Location = folder;
        LocationProblem = null;
        Changed();
        Wake();
        return null;
    }

    /// <summary>Picks up where the app left off (signed in, or the server is back).</summary>
    public void Resume()
    {
        _failed.Clear();
        foreach (var item in _items.Where(i => i.JobId is null || !Progress(i).Complete).ToList())
            if (item.JobId is null) Asking(Plan(item.Key)).Forget();
        Asking(FillSearchTexts()).Forget();
        Wake();
    }

    /// <summary>Deletes a file now; one that can't be deleted yet goes later. The caller saves (<see cref="Changed"/>).</summary>
    private void Delete(string path)
    {
        if (DeleteFile(path) is not { } problem) return;
        Console.Error.WriteLine($"[Downloads] couldn't delete {path}: {problem}");
        DeleteLater(path);
    }

    private void DeleteLater(string path)
    {
        _deleting.Add(Path.GetFullPath(path));
        _deleteDue = true;
        _deleteFailedBefore = false;
        Wake();
    }

    private void Cancel(Guid? job)
    {
        if (job is { } id && _api() is { } api) Cancel(api, id).Forget();
    }

    private static Task Cancel(ICoralApi api, Guid job) => Quiet(() => api.CancelSync(job));

    private async Task Asking(Task request)
    {
        _asking.Add(request);
        try { await request; }
        finally { _asking.Remove(request); }
    }

    private static async Task Quiet(Func<Task> call)
    {
        try { await call(); }
        catch (CoralApiException e) { Console.Error.WriteLine($"[Downloads] {e.Message}"); }
    }

    // MARK: Server

    /// <summary>Plans the download on the server and takes each track's link and size from the job.</summary>
    private async Task Plan(string key)
    {
        if (_api() is not { } api || _items.FirstOrDefault(i => i.Key == key) is not { } item) return;
        var cleared = _cleared;
        try
        {
            var job = await api.Sync(item.Scope, item.ScopeId, item.Quality);
            var k = cleared == _cleared ? _items.FindIndex(i => i.Key == key) : -1;
            // Removed or signed out while the server made the job: nobody downloads it.
            if (k < 0) await Cancel(api, job.Id);
            else
            {
                _items[k] = _items[k] with
                {
                    JobId = job.Id,
                    Entries = job.Tracks.Select(t =>
                    {
                        var e = Checked(new DownloadEntry(t.Track.Simple(), t.Container, t.FileSizeInBytes, t.Status.ToString(), t.Link, t.Error, t.SearchText));
                        // What's on this computer stays recorded as such (its size and status), with the fresh link.
                        return _items[k].Entries.FirstOrDefault(o => o.Track.Id == e.Track.Id && o.Status == Downloaded && o.Container == e.Container) is { } kept
                            ? e with { Size = kept.Size, Status = Downloaded, Error = null }
                            : e;
                    }).ToList(),
                };
                _failed.Remove(key);
                Changed();
            }
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Downloads] planning {item.Title} failed: {e.Message}");
            if (cleared != _cleared) return;
            _failed.Add(key);
            Changed(save: false);
        }
        Wake();
    }

    // MARK: Worker

    private void Wake() => _wake.Writer.TryWrite(true);

    private async Task Work()
    {
        await foreach (var __ in _wake.Reader.ReadAllAsync())
            while (true)
            {
                if (_deleteDue)
                {
                    await DeleteFiles();
                    continue;
                }
                if (Next() is not { } next) break;
                // An unplugged drive or a folder Coral can't write: wait (nothing is marked failed), look again soon.
                if (!CheckLocation())
                {
                    Task.Delay(LocationRetry).ContinueWith(_ => Wake(), TaskScheduler.Default).Forget();
                    break;
                }
                // Nothing one download throws stops the rest: log it, and look again soon (a permission
                // error mid-transfer used to end this loop until a restart).
                try
                {
                    await Fetch(next.Key, next.Entry);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine($"[Downloads] {next.Entry.Track.Title}: {e}");
                    Task.Delay(LocationRetry).ContinueWith(_ => Wake(), TaskScheduler.Default).Forget();
                    break;
                }
            }
    }

    /// <summary>
    /// Deletes what has to go, off the window's thread. A file that can't be deleted (in use, no permission, a drive that
    /// is away) keeps its place in the list and is tried again later; the others don't wait for it.
    /// </summary>
    private async Task DeleteFiles()
    {
        _deleteDue = false;
        List<string> gone = [];
        var delete = DeleteFile;
        foreach (var file in _deleting.ToList())
        {
            // A new file took this path meanwhile (MoveTo).
            if (!_deleting.Contains(file)) continue;
            _deletingNow = file;
            var problem = await Task.Run(() => delete(file));
            _deletingNow = null;
            if (problem is null) gone.Add(file);
            // Once: a drive can be away for days, and this runs every 30 s.
            else if (!_deleteFailedBefore) Console.Error.WriteLine($"[Downloads] deleting {file} later: {problem}");
        }
        // A path is free for a new download once the saved list doesn't name it: a restart would delete the new file.
        gone.RemoveAll(f => !_deleting.Remove(f));
        if (Save() is not null) _deleting.UnionWith(gone);
        Changed(save: false);
        if (_deleting.Count == 0 || _deleteWaits) return;
        var wait = _deleteFailedBefore ? LocationRetry : DeleteRetry;
        _deleteFailedBefore = true;
        DeleteAgain(wait).Forget();
    }

    private async Task DeleteAgain(TimeSpan wait)
    {
        _deleteWaits = true;
        await Task.Delay(wait);
        _deleteWaits = false;
        _deleteDue = true;
        Wake();
    }

    internal static TimeSpan LocationRetry = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Why downloads can't be saved in <see cref="Location"/> right now (an unplugged drive, no permission), or null.
    /// Downloading waits until it's fixed; the list and the files already there are kept.
    /// </summary>
    public string? LocationProblem { get; private set; }


    private bool HoldsDownloads => _items.Any(i => i.Entries.Any(e => e.Status == Downloaded));

    /// <summary>The folder a Change couldn't use, until the next Change (kept here, so it outlives the page).</summary>
    public string? Refused { get; private set; }

    /// <summary>Whether <paramref name="folder"/> exists (or can be made) and takes a file; the reason when not.</summary>
    /// <param name="create">Make the folder when it isn't there: the default, or a folder being moved to; never a chosen
    /// folder that has gone (a deleted folder or an unplugged drive says so instead of turning up again empty).</param>
    internal static string? Unwritable(string folder, bool create = true)
    {
        try
        {
            if (!create && !Directory.Exists(folder)) return "The folder isn’t there.";
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".coral-{Guid.NewGuid():N}.tmp");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return e.Message;
        }
    }

    /// <summary>Checks the folder, and tells the page when that changes.</summary>
    internal bool CheckLocation()
    {
        // A folder that held downloads and is gone (the default too) isn't made again, empty: it says so.
        var problem = Unwritable(Location, create: !HoldsDownloads);
        if (problem != LocationProblem)
        {
            if (problem is not null) Console.Error.WriteLine($"[Downloads] can't save to {Location}: {problem}");
            LocationProblem = problem;
            Changed(save: false);
        }
        return problem is null;
    }

    private sealed record Job(string Key, DownloadEntry Entry);

    private Job? Next()
    {
        // Signed out (the server ended the session): the rest waits for the next sign-in.
        if (Offline || _api() is null) return null;
        for (var k = _items.Count - 1; k >= 0; k--)
        {
            var item = _items[k];
            if (item.JobId is null || _failed.Contains(item.Key)) continue;
            if (item.Entries.FirstOrDefault(e => !IsOnDisk(e) && e.Link is not null && e.Status is not ("Failed" or "Unavailable") && e.Error is null
                    && !IsGoing(FileOf(e)) && !IsGoing(PartOf(FileOf(e)))) is { } entry)
                return new Job(item.Key, entry);
        }
        return null;
    }

    private async Task Fetch(string key, DownloadEntry e)
    {
        if (_api() is not { } api) return;
        if (Playback.Player.Rebase(api.Base, e.Link!) is not { } url)
        {
            Mark(key, e.Track.Id, "The server sent a bad link.");
            Changed();
            return;
        }
        var dest = FileOf(e);
        var part = PartOf(dest);
        using var cts = new CancellationTokenSource();
        _current = cts;
        _currentKey = key;
        Fetching = e.Track.Id;
        Written = 0;
        Speed = 0;
        Changed(save: false);
        var clock = Stopwatch.StartNew();
        try
        {
            if (!HoldsDownloads) Directory.CreateDirectory(Location);
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                Console.Error.WriteLine($"[Downloads] {e.Track.Title}: HTTP {code}");
                // An expired link, or a job the server forgot: plan again.
                if (code is 403 or 404 or 410) await Asking(Plan(key)).WaitAsync(cts.Token);
                else Mark(key, e.Track.Id, $"HTTP {code}");
                return;
            }
            await using (var body = await response.Content.ReadAsStreamAsync(cts.Token))
            await using (var file = File.Create(part))
            {
                var buffer = new byte[81920];
                int n;
                while ((n = await body.ReadAsync(buffer, cts.Token)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, n), cts.Token);
                    Written += n;
                    if (clock.Elapsed.TotalSeconds > 0.5) Speed = Written / clock.Elapsed.TotalSeconds;
                    if (clock.ElapsedMilliseconds - _lastNotify > 250)
                    {
                        _lastNotify = clock.ElapsedMilliseconds;
                        Version++;
                    }
                }
            }
            File.Move(part, dest, overwrite: true);
            Console.Error.WriteLine($"[Downloads] saved {Path.GetFileName(dest)}");
            // Removed, or the folder changed, as the last bytes came: no download has this file.
            // (No container yet: the same download started again, and the server is planning it.)
            if (dest != FileOf(e) || !_items.Any(i => i.Entries.Any(x => x.Track.Id == e.Track.Id && (x.Container is null || x.Container == e.Container))))
                Delete(dest);
            else Saved(e.Track.Id, e.Container, FileLength(dest));
        }
        catch (OperationCanceledException)
        {
            Delete(part);
        }
        catch (HttpRequestException ex)
        {
            // Offline, or the server went away: stop, and try again when it's back.
            Console.Error.WriteLine($"[Downloads] {e.Track.Title}: {ex.Message}");
            Delete(part);
            _failed.Add(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Downloads] {e.Track.Title}: {ex.Message}");
            Delete(part);
            // The folder went away mid-download: wait for it, rather than failing the track.
            if (!CheckLocation()) return;
            Mark(key, e.Track.Id, ex.Message);
        }
        finally
        {
            _current = null;
            _currentKey = null;
            Fetching = null;
            Written = 0;
            Changed();
        }
    }

    /// <summary>
    /// The entry's status once its file is saved: downloads.json then says what's on disk, with the file's size, which is
    /// the truth while the folder can't be read (else a restart with the drive away turns them back into downloads).
    /// </summary>
    public const string Downloaded = "Downloaded";

    private void Saved(Guid trackId, string? container, long size)
    {
        for (var k = 0; k < _items.Count; k++)
            if (_items[k].Entries.Any(x => x.Track.Id == trackId && x.Container == container))
                _items[k] = _items[k] with
                {
                    Entries = _items[k].Entries.Select(x => x.Track.Id == trackId && x.Container == container
                        ? x with { Status = Downloaded, Size = size > 0 ? size : x.Size, Error = null } : x).ToList(),
                };
    }

    private void Mark(string key, Guid trackId, string error)
    {
        var k = _items.FindIndex(i => i.Key == key);
        if (k < 0) return;
        _items[k] = _items[k] with
        {
            Entries = _items[k].Entries.Select(x => x.Track.Id == trackId ? x with { Status = "Failed", Error = error } : x).ToList(),
        };
    }

    /// <summary>The track downloading now, 0...1 (its row's ring).</summary>
    public double FetchFraction =>
        Fetching is { } id && _items.SelectMany(i => i.Entries).FirstOrDefault(e => e.Track.Id == id)?.Size is > 0 and var size
            ? Math.Min(1, (double)Written / size) : 0;

    partial void OnVersionChanged(int value)
    {
        OnPropertyChanged(nameof(Busy));
        OnPropertyChanged(nameof(OverallFraction));
        OnPropertyChanged(nameof(FetchFraction));
    }

    partial void OnOfflineChanged(bool value)
    {
        if (!value) Resume();
        Version++;
    }
}
