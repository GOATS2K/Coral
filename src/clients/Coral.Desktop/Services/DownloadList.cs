using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>Work on the download folder. Only one runs at a time, so a delete never meets a download.</summary>
internal abstract record DownloadJob;

/// <param name="Files">Full paths.</param>
/// <param name="Logs">A file that can't be deleted is worth a line in the log: once, as a drive can be away for days.</param>
internal sealed record DeleteJob(IReadOnlyList<string> Files, bool Logs) : DownloadJob;

/// <summary>One file, with all it takes to fetch it.</summary>
/// <param name="Key">The download it was picked from.</param>
/// <param name="File">Where it goes.</param>
/// <param name="MakesFolder">The folder may be made. False once it held downloads: a folder that is gone then says so.</param>
internal sealed record FetchJob(string Key, DownloadEntry Entry, Uri Url, string File, bool MakesFolder) : DownloadJob
{
    public Guid TrackId => Entry.Track.Id;
    public string Folder => Path.GetDirectoryName(File)!;
    public string Part => DownloadList.PartOf(File);
}

/// <summary>Finds out about a folder before anything moves out of it (<see cref="DownloadFiles.Check"/>).</summary>
internal sealed record CheckJob(string From, string To) : DownloadJob;

/// <summary>Moves one file to the folder in use.</summary>
/// <param name="SameDrive">A rename is enough.</param>
internal sealed record MoveJob(string From, string To, bool SameDrive) : DownloadJob;

/// <summary>A question to the server about a download. Its answer counts only while the list still waits for it.</summary>
internal sealed record PlanRequest(DownloadItem Item);

/// <summary>What a Remove takes off the list.</summary>
/// <param name="Files">The files to delete now, full paths. One that can't be deleted goes to <see cref="DownloadList.Delete"/>.</param>
/// <param name="JobId">The server's job to cancel.</param>
internal sealed record Removal(IReadOnlyList<string> Files, Guid? JobId = null);

/// <summary>How a <see cref="FetchJob"/> ended.</summary>
internal abstract record FetchResult
{
    /// <summary>The .part file, when it couldn't be deleted.</summary>
    public string? Leftover { get; init; }

    public sealed record Saved(long Size) : FetchResult;
    /// <summary>The link no longer works (403, 404, 410).</summary>
    public sealed record Refused(int Code) : FetchResult;
    /// <summary>The track gets this error.</summary>
    public sealed record Failed(string Error, bool NoSpace = false, int? Code = null) : FetchResult;
    public sealed record ServerAway : FetchResult;
    public sealed record FolderAway(string Problem) : FetchResult;
    /// <summary>The worker stopped it.</summary>
    public sealed record Stopped : FetchResult;
    /// <summary>An exception nobody expected.</summary>
    public sealed record Threw : FetchResult;
}

/// <summary>
/// The downloads and their rules: what is kept, what has to go, and what to do next. It has no disk, no network and no
/// clock: <see cref="DownloadWorker"/> tells it what is on the disk, how a job ended and the time (counted from the
/// worker's start).
/// The rule of <see cref="Next"/>: work is only given out when it can be done, and the same work comes back only after the
/// list changed, the user did something, or time has passed (<see cref="WakeAt"/>).
/// </summary>
internal sealed class DownloadList(string location, DownloadIndex index)
{
    /// <summary>How long a refused link waits for a new one: the first time not at all, as a link can be old.</summary>
    internal static readonly IReadOnlyList<TimeSpan> RefusedWaits = [TimeSpan.Zero, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly HashSet<string> _deleting = [.. index.Deleting ?? []];
    private TimeSpan? _deleteAt = index.Deleting is { Count: > 0 } ? TimeSpan.Zero : null;
    private bool _deleteFailedBefore;

    private string? _chosen = index.Location;
    private List<string> _movingFrom = [.. index.MovingFrom ?? []];
    /// <summary>Folders files may move out of, and whether each is on the drive of <see cref="Location"/>.</summary>
    private readonly Dictionary<string, bool> _checked = [];
    /// <summary>Files that couldn't be moved: the others go first.</summary>
    private readonly HashSet<string> _unmoved = [];
    /// <summary>Until then nothing moves.</summary>
    private TimeSpan? _moveAt;

    /// <summary>Downloads to ask the server about, and when.</summary>
    private readonly Dictionary<string, TimeSpan> _plans = [];
    /// <summary>Downloads the server is being asked about.</summary>
    private readonly Dictionary<string, PlanRequest> _planning = [];
    /// <summary>Downloads that wait for a start or a reconnect: the server is away.</summary>
    private readonly HashSet<string> _failed = [];
    /// <summary>Refused links in a row, by download. Not saved: a restart counts again.</summary>
    private readonly Dictionary<string, int> _refused = [];
    /// <summary>Files that were tried, and when they may be tried again. The safety net under the rule of <see cref="Next"/>.</summary>
    private readonly Dictionary<string, TimeSpan> _held = [];
    private TimeSpan? _pausedUntil;

    /// <summary>The names in <see cref="Location"/> and in each folder of <see cref="MovingFrom"/> when they were last read; null while one can't be read.</summary>
    private Dictionary<string, HashSet<string>?> _names = [];
    /// <summary>The tracks on the disk when the folder could last be read.</summary>
    private IReadOnlyDictionary<Guid, string>? _known;
    /// <summary>Sizes of files the list has none for, by name.</summary>
    private readonly Dictionary<string, long> _sizes = [];
    private IReadOnlyDictionary<Guid, string>? _local;

    /// <summary>The downloads, newest first. Every change makes a new list, so a reader can keep one.</summary>
    public IReadOnlyList<DownloadItem> Items { get; private set; } = index.Items.Select(i => i with { Entries = i.Entries.Select(Checked).ToList() }).ToList();
    public DownloadOwner? Owner { get; private set; } = index.Owner;
    /// <summary>The folder in use: the one the saved list names wins over the one in the preferences.</summary>
    public string Location => _chosen ?? location;
    public IReadOnlyList<string> MovingFrom => _movingFrom;
    /// <summary>While a folder has a file, that one counts and the one in <see cref="Location"/> doesn't: it can be an older one.</summary>
    private IEnumerable<string> Folders => _movingFrom.Append(Location);
    /// <summary>Why nothing can be saved in <see cref="Location"/> now, or null.</summary>
    public string? LocationProblem { get; private set; }
    /// <summary>The folder a Change couldn't use, until the next Change.</summary>
    public string? Refused { get; set; }
    public bool Offline { get; set; }
    /// <summary>The file being fetched, until <see cref="Fetched"/>.</summary>
    public FetchJob? Fetching { get; private set; }
    /// <summary>The list differs from downloads.json.</summary>
    public bool Unsaved { get; set; }
    /// <summary>The first wait before a file that couldn't be deleted is tried again; then <see cref="DownloadStore.LocationRetry"/>.</summary>
    public TimeSpan DeleteRetry { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>What downloads.json holds.</summary>
    public DownloadIndex Index => new(Items, _deleting.ToList(), Owner, _chosen, _movingFrom);
    public bool HoldsDownloads => Items.Any(i => i.Entries.Any(e => e.Status == DownloadEntry.Downloaded));

    // MARK: Files

    private static string NameOf(DownloadEntry e) => $"{e.Track.Id}.{e.Container ?? "audio"}";
    /// <summary>Where a download puts the file.</summary>
    private string FileOf(DownloadEntry e) => Path.Combine(Location, NameOf(e));
    public static string PartOf(string file) => file + ".part";

    /// <summary>An entry whose container could lead out of the folder never downloads, and names no file.</summary>
    private static DownloadEntry Checked(DownloadEntry e) => DownloadFiles.IsContainer(e.Container)
        ? e : e with { Container = null, Status = "Failed", Error = "The server sent a bad file type." };

    public bool IsGoing(string file) => _deleting.Count > 0 && _deleting.Contains(Path.GetFullPath(file));

    /// <summary>The file of every track on the disk. A new dictionary after each change.</summary>
    public IReadOnlyDictionary<Guid, string> Local => _local ??= ReadLocal();

    private Dictionary<Guid, string> ReadLocal()
    {
        var local = new Dictionary<Guid, string>();
        foreach (var e in Items.SelectMany(i => i.Entries))
            if (!local.ContainsKey(e.Track.Id) && (Folders.FirstOrDefault(f => Has(f, NameOf(e))) ?? Folders.FirstOrDefault(f => MayHave(f, e))) is { } folder)
                local[e.Track.Id] = Path.Combine(folder, NameOf(e));
        _known = local;
        return local;
    }

    private bool Has(string folder, string name) => _names.GetValueOrDefault(folder)?.Contains(name) == true && !IsGoing(Path.Combine(folder, name));

    /// <summary>
    /// The folder is away, or wasn't read yet: what downloads.json records as saved, and what was last seen there, counts.
    /// So finished downloads don't turn back into downloads.
    /// </summary>
    private bool MayHave(string folder, DownloadEntry e) => _names.GetValueOrDefault(folder) is null && Path.Combine(folder, NameOf(e)) is var file
        && !IsGoing(file) && (e.Status == DownloadEntry.Downloaded || _known?.GetValueOrDefault(e.Track.Id) == file);

    public bool IsOnDisk(DownloadEntry e) => Path.GetFileName(Local.GetValueOrDefault(e.Track.Id)) == NameOf(e);

    /// <summary>The size of a file on the disk. A saved entry has it; 0 when nobody knows.</summary>
    public long SizeOf(DownloadEntry e) =>
        e.Status != DownloadEntry.Downloaded && _sizes.GetValueOrDefault(NameOf(e)) is > 0 and var size ? size : e.Size ?? _sizes.GetValueOrDefault(NameOf(e));

    /// <summary>The worker read the folders.</summary>
    /// <param name="names">The names in <see cref="Location"/>; null when it can't be read (an unplugged drive, no permission).</param>
    /// <param name="from">The same for each folder of <see cref="MovingFrom"/>.</param>
    public void Seen(HashSet<string>? names, IReadOnlyDictionary<string, HashSet<string>?>? from = null)
    {
        _names = new Dictionary<string, HashSet<string>?>(from ?? new Dictionary<string, HashSet<string>?>()) { [Location] = names };
        _local = null;
        // One that went away can come back as another folder.
        foreach (var folder in _checked.Keys.Where(f => _names.GetValueOrDefault(f) is null).ToList()) _checked.Remove(folder);
        if (_movingFrom.RemoveAll(IsEmpty) > 0) Unsaved = true;
        if (names is null) return;
        foreach (var name in _sizes.Keys.Where(n => _names.Values.All(here => here?.Contains(n) == false)).ToList()) _sizes.Remove(name);
        foreach (var path in _held.Keys.Where(p => names.Contains(Path.GetFileName(p))).ToList()) _held.Remove(path);
    }

    /// <summary>Whether a folder of <see cref="MovingFrom"/> holds nothing of the list any more.</summary>
    private bool IsEmpty(string folder) => _names.GetValueOrDefault(folder) is null ? !HoldsDownloads
        : !FileNames.Any(n => Has(folder, n) || Has(folder, PartOf(n)));

    private IEnumerable<string> FileNames => Items.SelectMany(i => i.Entries).Select(NameOf);

    /// <summary>Files on the disk whose size only the disk knows.</summary>
    public IReadOnlyList<string> Unsized => Items.SelectMany(i => i.Entries)
        .Where(e => (e.Status != DownloadEntry.Downloaded || e.Size is null) && IsOnDisk(e))
        .Where(e => !_sizes.ContainsKey(NameOf(e))).Select(e => Local[e.Track.Id]).Distinct().ToList();

    public void Sized(string file, long size) => _sizes[Path.GetFileName(file)] = size;

    // MARK: What the user does

    /// <summary>Starts (or restarts) a download: the server plans it first.</summary>
    public void Download(DownloadItem item, TimeSpan now)
    {
        Woken();
        Forget(item.Key);
        Replace([item, .. Items.Where(i => i.Key != item.Key)]);
        _plans[item.Key] = now;
    }

    /// <summary>Stops a download, keeping the tracks already done. With none done it goes away.</summary>
    /// <returns>The server's job to cancel.</returns>
    public Guid? Stop(string key)
    {
        Woken();
        if (Find(key) is not { } item) return null;
        Forget(key);
        var kept = item.Entries.Where(IsOnDisk).ToList();
        if (kept.Count == 0) Replace(Items.Where(i => i.Key != key));
        else Change(key, i => i with { Entries = kept });
        return item.JobId;
    }

    /// <summary>Remove download: the files no other download needs, and the entry.</summary>
    public Removal Remove(string key)
    {
        Woken();
        if (Find(key) is not { } item) return new Removal([]);
        Forget(key);
        var others = Items.Where(i => i.Key != key).SelectMany(i => i.Entries).Select(e => e.Track.Id).ToHashSet();
        Replace(Items.Where(i => i.Key != key));
        return new Removal(item.Entries.Where(e => !others.Contains(e.Track.Id)).SelectMany(FilesOf).ToList(), item.JobId);
    }

    /// <summary>A track's Remove download: from every download that has it.</summary>
    public Removal RemoveTrack(Guid trackId)
    {
        Woken();
        var files = Items.SelectMany(i => i.Entries).Where(e => e.Track.Id == trackId).SelectMany(FilesOf).Distinct().ToList();
        // A download with only this track goes; one the server hasn't planned yet has no tracks, and stays.
        Replace(Items.Where(i => i.Entries.Count == 0 || i.Entries.Any(e => e.Track.Id != trackId))
            .Select(i => i with { Entries = i.Entries.Where(e => e.Track.Id != trackId).ToList() }));
        return new Removal(files);
    }

    /// <summary>All paths a track's file can have, with the .part files a crash left in the folders it moves out of.</summary>
    private IEnumerable<string> FilesOf(DownloadEntry e) => Folders.Select(f => Path.Combine(f, NameOf(e)))
        .Concat(Folders.Where(f => Has(f, PartOf(NameOf(e)))).Select(f => Path.Combine(f, PartOf(NameOf(e)))));

    /// <summary>
    /// Sign out, and another account that signs in: every download goes, the finished and the running ones. The caller
    /// saves the list first, then calls <see cref="Cleared"/>, or <see cref="Restore"/> when it can't be saved.
    /// </summary>
    /// <param name="next">Whose downloads come next.</param>
    public void Clear(DownloadOwner? next)
    {
        foreach (var e in Items.SelectMany(i => i.Entries))
        foreach (var folder in Folders)
        {
            var file = Path.Combine(folder, NameOf(e));
            // The running download can still land. With the folder away, the files recorded as saved are in it.
            var running = Fetching?.TrackId == e.Track.Id;
            if (e.Status == DownloadEntry.Downloaded || running || Has(folder, NameOf(e))) _deleting.Add(Path.GetFullPath(file));
            if (running || Has(folder, PartOf(NameOf(e)))) _deleting.Add(Path.GetFullPath(PartOf(file)));
        }
        _movingFrom = [];
        Replace([]);
        Owner = next;
    }

    /// <summary>The empty list is saved: the files go, and no answer about the old list counts.</summary>
    public void Cleared(TimeSpan now)
    {
        Woken();
        _failed.Clear();
        _refused.Clear();
        _plans.Clear();
        _planning.Clear();
        _texts.Clear();
        _known = null;
        _deleteAt = now;
        _deleteFailedBefore = false;
    }

    /// <summary>Back to what the list was: it couldn't be saved, so nothing may be deleted.</summary>
    public void Restore(DownloadIndex index)
    {
        _deleting.Clear();
        _deleting.UnionWith(index.Deleting ?? []);
        _chosen = index.Location;
        _movingFrom = [.. index.MovingFrom ?? []];
        Replace(index.Items);
        Owner = index.Owner;
    }

    /// <summary>
    /// Whether the account is another one than the last: by the server's user id, or by name while no id was saved. With no
    /// owner saved nobody can tell whose the downloads are, and they stay.
    /// </summary>
    public bool IsOther(DownloadOwner owner) => Owner is { } last && (last.Id is { } id ? id != owner.Id : last.Name != owner.Name);

    public void Own(DownloadOwner owner)
    {
        if (Owner == owner) return;
        Owner = owner;
        Unsaved = true;
    }

    /// <summary>Picks up where the app left off (signed in, or the server is back).</summary>
    public void Resume(TimeSpan now)
    {
        Woken();
        _failed.Clear();
        _refused.Clear();
        foreach (var key in _plans.Keys.Concat(_planning.Keys).Concat(Items.Where(i => i.JobId is null).Select(i => i.Key)).ToHashSet()) _plans[key] = now;
        _texts.Clear();
        // An item with no job is planned now, which brings the texts.
        foreach (var item in Items.Where(i => i.JobId is not null && LacksText(i))) _texts.Enqueue(item.Key);
    }

    /// <summary>What waited for a time may be tried now: the user did something, or the folder is back.</summary>
    public void Woken()
    {
        _held.Clear();
        _pausedUntil = null;
        _moveAt = null;
    }

    private void Forget(string key)
    {
        _plans.Remove(key);
        _planning.Remove(key);
        _failed.Remove(key);
        _refused.Remove(key);
    }

    // MARK: The folder

    /// <summary>Whether the folder takes files.</summary>
    /// <returns>Whether that changed.</returns>
    public bool Folder(string? problem)
    {
        if (problem == LocationProblem) return false;
        LocationProblem = problem;
        return true;
    }

    /// <summary>Folders whose files stand in <see cref="Location"/> too and that weren't checked yet: <see cref="Change"/> needs that.</summary>
    public IReadOnlyList<string> Unchecked => _movingFrom.Where(f => !_checked.ContainsKey(f) && Copies(f).Any()).ToList();

    /// <summary>The files in <see cref="Location"/> that don't count, as <paramref name="folder"/> still has them.</summary>
    private IEnumerable<string> Copies(string folder) => FileNames.Where(n => Has(folder, n) && Has(Location, n)).Select(n => Path.Combine(Location, n));

    /// <summary>
    /// Another folder is in use now, and the files move there one by one. A copy of a file that is still in an old folder goes
    /// first, so each file is in one folder only. The caller saves this, or calls <see cref="Restore"/> when it can't.
    /// </summary>
    public void Change(string folder, TimeSpan now)
    {
        var copies = _movingFrom.Where(_checked.ContainsKey).SelectMany(Copies).ToList();
        if (copies.Count > 0) Delete(copies, now);
        if (HoldsDownloads || _names.GetValueOrDefault(Location) is not null) _movingFrom.Add(Location);
        _movingFrom.Remove(folder);
        _chosen = folder;
        _checked.Clear();
        _unmoved.Clear();
        LocationProblem = null;
        _local = null;
        Woken();
        Unsaved = true;
    }

    /// <summary>What <see cref="DownloadFiles.Check"/> found out about a folder of <see cref="MovingFrom"/>.</summary>
    public void Checked(string folder, FolderCheck check, TimeSpan now)
    {
        if (check == FolderCheck.Unknown) _moveAt = now + DownloadStore.LocationRetry;
        else if (check == FolderCheck.SameFolder)
        {
            _movingFrom.Remove(folder);
            _local = null;
            Unsaved = true;
        }
        else
        {
            _checked[folder] = check == FolderCheck.SameDrive;
            // What a crash left when this folder was the one in use.
            if (FileNames.Select(PartOf).Where(n => Has(folder, n)).Select(n => Path.Combine(folder, n)).ToList() is { Count: > 0 } parts) Delete(parts, now);
        }
    }

    /// <summary>The next step of the move. It needs no server.</summary>
    private DownloadJob? NextMove(TimeSpan now)
    {
        if (_movingFrom.Count == 0 || _moveAt > now) return null;
        foreach (var folder in _movingFrom.Where(f => _names.GetValueOrDefault(f) is not null))
        {
            if (!_checked.TryGetValue(folder, out var sameDrive)) return new CheckJob(folder, Location);
            var names = FileNames.Where(n => Has(folder, n)).ToList();
            if ((names.Find(n => !_unmoved.Contains(n)) ?? names.FirstOrDefault()) is not { } name) continue;
            var to = Path.GetFullPath(Path.Combine(Location, name));
            // An older file there still had to go. The new one takes its path, and the saved list must not name it then.
            if (_deleting.Remove(to) | _deleting.Remove(PartOf(to))) Unsaved = true;
            return new MoveJob(Path.Combine(folder, name), to, sameDrive);
        }
        _moveAt = now + DownloadStore.LocationRetry;
        return null;
    }

    /// <summary>A move ended.</summary>
    public void Moved(MoveJob job, MoveResult result, TimeSpan now)
    {
        var name = Path.GetFileName(job.From);
        if (result.Leftover is { } file) Delete([file], now);
        if (result.Problem is null)
        {
            _unmoved.Remove(name);
            return;
        }
        // Each one had its turn: again from the first.
        if (!_unmoved.Add(name)) _unmoved.Clear();
        _moveAt = now + DownloadStore.LocationRetry;
    }

    // MARK: Deleting

    /// <summary>These files couldn't be deleted, and go later. Until one is gone it doesn't count as downloaded, and nothing is written to its path.</summary>
    public void Delete(IEnumerable<string> files, TimeSpan now)
    {
        var before = _deleting.Count;
        _deleting.UnionWith(files.Select(Path.GetFullPath));
        if (_deleting.Count == before && _deleteAt is null) return;
        _deleteAt = now;
        _deleteFailedBefore = false;
        _local = null;
        Unsaved = true;
    }

    /// <summary>
    /// A delete job ended. A path is free for a new download once the saved list doesn't name it (a restart would delete the
    /// new file), so the caller saves, and calls <see cref="NotFreed"/> when it can't.
    /// </summary>
    public void Deleted(IReadOnlyList<string> gone, TimeSpan now)
    {
        _deleting.ExceptWith(gone);
        foreach (var file in gone) _names.GetValueOrDefault(Path.GetDirectoryName(file)!)?.Remove(Path.GetFileName(file));
        _local = null;
        if (gone.Count > 0) Unsaved = true;
        DeleteLater(now);
    }

    public void NotFreed(IReadOnlyList<string> gone, TimeSpan now)
    {
        _deleting.UnionWith(gone);
        _local = null;
        DeleteLater(now);
    }

    private void DeleteLater(TimeSpan now)
    {
        // Files added while the job ran keep their time.
        if (_deleting.Count == 0 || _deleteAt is not null) return;
        _deleteAt = now + (_deleteFailedBefore ? DownloadStore.LocationRetry : DeleteRetry);
        _deleteFailedBefore = true;
    }

    // MARK: The next work

    /// <summary>The next job for the disk, or null. Nothing else may run on the folder until it has ended.</summary>
    /// <param name="server">The server's address; null while nobody is signed in to one with downloads.</param>
    public DownloadJob? Next(TimeSpan now, Uri? server)
    {
        if (_deleteAt <= now && _deleting.Count > 0)
        {
            _deleteAt = null;
            return new DeleteJob(_deleting.ToList(), Logs: !_deleteFailedBefore);
        }
        return NextFile(now, server) ?? NextMove(now);
    }

    private FetchJob? NextFile(TimeSpan now, Uri? server)
    {
        if (Offline || server is null || _pausedUntil > now) return null;
        // Oldest download first.
        foreach (var item in Items.Reverse())
        {
            if (item.JobId is null || _failed.Contains(item.Key) || _plans.ContainsKey(item.Key) || _planning.ContainsKey(item.Key)) continue;
            foreach (var e in item.Entries.Where(e => CanFetch(e, now)))
            {
                if (UrlOf(server, e.Link!) is { } url) return Fetching = new FetchJob(item.Key, e, url, FileOf(e), !HoldsDownloads);
                // Never the link: its signature opens the file with no sign-in.
                Console.Error.WriteLine($"[Downloads] the server sent a bad link for track {e.Track.Id}");
                Mark(item.Key, e.Track.Id, "The server sent a bad link.");
            }
        }
        return null;
    }

    private bool CanFetch(DownloadEntry e, TimeSpan now)
    {
        if (e.Link is null || e.Status is "Failed" or "Unavailable" || e.Error is not null || IsOnDisk(e)) return false;
        var file = FileOf(e);
        return !IsGoing(file) && !IsGoing(PartOf(file)) && !(_held.GetValueOrDefault(file) > now);
    }

    public static Uri? UrlOf(Uri server, string link)
    {
        try { return Playback.Player.Rebase(server, link); }
        catch (UriFormatException e)
        {
            Console.Error.WriteLine($"[Downloads] a link that can't be read: {e.Message}");
            return null;
        }
    }

    /// <summary>Whether a download still wants the file, at the path it goes to.</summary>
    public bool Wants(FetchJob job) => Path.GetDirectoryName(FileOf(job.Entry)) == job.Folder && !IsGoing(job.File)
        // No container yet: the same download started again, and the server is planning it.
        && Items.Any(i => i.Entries.Any(e => e.Track.Id == job.TrackId && (e.Container is null || e.Container == job.Entry.Container)));

    /// <summary>The file from <see cref="Next"/> ended. Whatever happened, it isn't given out again at once.</summary>
    /// <returns>A file to delete now: it was removed as its last bytes came, and no download has it. Else null.</returns>
    public string? Fetched(FetchJob job, FetchResult result, TimeSpan now)
    {
        Fetching = null;
        if (result.Leftover is { } part) Delete([part], now);
        // Cleared: the path waits to be deleted already.
        if (result is FetchResult.Saved && !Wants(job)) return IsGoing(job.File) ? null : job.File;
        if (result is not (FetchResult.Stopped or FetchResult.Refused)) _held[job.File] = now + DownloadStore.LocationRetry;
        switch (result)
        {
            case FetchResult.Saved saved:
                _refused.Remove(job.Key);
                _names.GetValueOrDefault(Location)?.Add(Path.GetFileName(job.File));
                _sizes[Path.GetFileName(job.File)] = saved.Size;
                ChangeEntries(e => e.Track.Id == job.TrackId && e.Container == job.Entry.Container,
                    e => e with { Status = DownloadEntry.Downloaded, Size = saved.Size > 0 ? saved.Size : e.Size, Error = null });
                break;
            case FetchResult.Refused refused when Find(job.Key) is not null:
                Refuse(job, refused.Code, now);
                break;
            case FetchResult.Failed failed:
                Mark(job.Key, job.TrackId, failed.Error);
                break;
            case FetchResult.ServerAway:
                _failed.Add(job.Key);
                break;
            // Of the folder in use before a Change…: it says nothing about this one.
            case FetchResult.FolderAway when job.Folder != Path.GetDirectoryName(FileOf(job.Entry)):
                break;
            case FetchResult.FolderAway away:
                Folder(away.Problem);
                _pausedUntil = now + DownloadStore.LocationRetry;
                break;
            case FetchResult.Threw:
                _pausedUntil = now + DownloadStore.LocationRetry;
                break;
        }
        return null;
    }

    /// <summary>
    /// An expired link, or a job the server forgot: the download is planned again. When the new links are refused too, it
    /// waits longer each time, and then the track gets the error. The next track of the download gets it at once.
    /// </summary>
    private void Refuse(FetchJob job, int code, TimeSpan now)
    {
        var before = _refused.GetValueOrDefault(job.Key);
        _refused[job.Key] = before + 1;
        if (before < RefusedWaits.Count) _plans[job.Key] = now + RefusedWaits[before];
        else Mark(job.Key, job.TrackId, RefusedError(code));
    }

    private static string RefusedError(int code) => $"HTTP {code}";
    public static bool IsRefused(int code) => code is 403 or 404 or 410;
    private static readonly HashSet<string> RefusedErrors = [RefusedError(403), RefusedError(404), RefusedError(410)];

    /// <summary>The next time something waits for, or null.</summary>
    public TimeSpan? WakeAt(TimeSpan now)
    {
        TimeSpan? first = null;
        foreach (var at in _held.Values.Concat(_plans.Values).Append(_deleteAt ?? now).Append(_pausedUntil ?? now).Append(_moveAt ?? now))
            if (at > now && (first is null || at < first)) first = at;
        return first;
    }

    // MARK: The server's plan

    /// <summary>The next download to ask the server about, or null. Any number of these can run at once.</summary>
    public PlanRequest? NextPlan(TimeSpan now)
    {
        if (Offline) return null;
        foreach (var key in _plans.Where(p => p.Value <= now).Select(p => p.Key).ToList())
        {
            _plans.Remove(key);
            if (Find(key) is { } item) return _planning[key] = new PlanRequest(item);
        }
        return null;
    }

    /// <summary>The server planned the download: each track's link, size and file type.</summary>
    /// <returns>False when nobody waits for it any more (removed, stopped, started again or signed out): the job has to be cancelled.</returns>
    public bool Planned(PlanRequest request, SyncJobDto job)
    {
        if (!Answered(request)) return false;
        Change(request.Item.Key, item =>
        {
            var before = item.Entries.GroupBy(e => e.Track.Id).ToDictionary(g => g.Key, g => g.First());
            return item with
            {
                JobId = job.Id,
                Entries = job.Tracks.Select(t => Kept(before.GetValueOrDefault(t.Track.Id),
                    Checked(new DownloadEntry(t.Track.Simple(), t.Container, t.FileSizeInBytes, t.Status.ToString(), t.Link, t.Error, t.SearchText, t.FileName, t.FileModifiedAt)))).ToList(),
            };
        });
        return true;
    }

    /// <summary>
    /// What's on this computer stays recorded as such (its size, time and status), with the fresh link. A track whose links were
    /// refused to the last try keeps its error until the user downloads it again.
    /// </summary>
    private static DownloadEntry Kept(DownloadEntry? before, DownloadEntry planned) =>
        before is null ? planned
        : before.Status == DownloadEntry.Downloaded && before.Container == planned.Container
            ? planned with { Size = before.Size, FileModifiedAt = before.FileModifiedAt ?? planned.FileModifiedAt, Status = DownloadEntry.Downloaded, Error = null }
        : before.Error is { } error && RefusedErrors.Contains(error) ? planned with { Status = "Failed", Error = error }
        : planned;

    /// <summary>The server couldn't plan it: it waits for a start or a reconnect.</summary>
    public void NotPlanned(PlanRequest request)
    {
        if (Answered(request)) _failed.Add(request.Item.Key);
    }

    private bool Answered(PlanRequest request) =>
        ReferenceEquals(_planning.GetValueOrDefault(request.Item.Key), request) && _planning.Remove(request.Item.Key);

    /// <summary>Whether a download waits for the server to come back.</summary>
    public bool IsStalled(DownloadItem item) => _failed.Contains(item.Key);

    // MARK: Search texts

    private readonly Queue<string> _texts = [];

    private static bool LacksText(DownloadItem item) => item.Entries.Any(e => e.SearchText is null);

    /// <summary>The next download from before search texts were saved, or null. <see cref="Resume"/> asks for them.</summary>
    public DownloadItem? NextText()
    {
        while (!Offline && _texts.TryDequeue(out var key))
            if (Find(key) is { JobId: not null } item && LacksText(item)) return item;
        return null;
    }

    /// <summary>The server's search texts by track; a track it has none for gets an empty one.</summary>
    public void Texts(DownloadItem asked, IReadOnlyDictionary<Guid, string> texts)
    {
        // Another job: removed, or signed out, and downloaded again meanwhile.
        if (Find(asked.Key)?.JobId != asked.JobId) return;
        Change(asked.Key, i => i with { Entries = i.Entries.Select(e => e.SearchText is null ? e with { SearchText = texts.GetValueOrDefault(e.Track.Id, "") } : e).ToList() });
    }

    /// <summary>The server is away: the next start or reconnect asks again.</summary>
    public void NoTexts() => _texts.Clear();

    // MARK: Changes

    private DownloadItem? Find(string key) => Items.FirstOrDefault(i => i.Key == key);

    private void Replace(IEnumerable<DownloadItem> items)
    {
        Items = items.ToList();
        _local = null;
        Unsaved = true;
    }

    private void Change(string key, Func<DownloadItem, DownloadItem> change)
    {
        if (Find(key) is not null) Replace(Items.Select(i => i.Key == key ? change(i) : i));
    }

    private void ChangeEntries(Func<DownloadEntry, bool> which, Func<DownloadEntry, DownloadEntry> change) =>
        Replace(Items.Select(i => i.Entries.Any(which) ? i with { Entries = i.Entries.Select(e => which(e) ? change(e) : e).ToList() } : i));

    private void Mark(string key, Guid trackId, string error) =>
        Change(key, i => i with { Entries = i.Entries.Select(e => e.Track.Id == trackId ? e with { Status = "Failed", Error = error } : e).ToList() });
}
