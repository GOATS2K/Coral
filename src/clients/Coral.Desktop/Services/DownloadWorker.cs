using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>
/// The one owner of the downloads: it holds the <see cref="DownloadList"/>, and only it and its job touch the files. Commands
/// from the window, the end of a job, answers from the server and the timer all come through one <see cref="WorkLoop"/> on
/// background threads. After each of them a round reads the folder, starts what <see cref="DownloadList.Next"/> gives, saves
/// the list and hands the window a <see cref="DownloadSnapshot"/>. Then the loop waits, so a round that changes nothing waits.
/// One job (a file or the deletes) runs beside the loop, so the loop answers at once during a slow one.
/// </summary>
internal sealed class DownloadWorker
{
    /// <param name="End">Never throws. It gives what the loop does with the list once the job has ended.</param>
    private sealed record RunningJob(DownloadJob Job, CancellationTokenSource Stop, Task<Action> End);

    private readonly WorkLoop _loop;
    private readonly DownloadList _list;
    private readonly DownloadFiles _files;
    private readonly DownloadTransfer _transfer;
    private readonly DownloadRequests _server;
    private readonly Action<DownloadSnapshot> _show;
    private readonly TimeProvider _time;
    private readonly long _started;
    private readonly ITimer _timer;

    private RunningJob? _running;
    private RunningTrack? _track;
    private DriveSpace? _space;
    private string? _problem;
    private DownloadSnapshot _snapshot;
    private bool _askingTexts;

    /// <param name="api">The server of the signed-in user; null while there is none with downloads.</param>
    /// <param name="show">Called on a background thread with each new snapshot.</param>
    public DownloadWorker(DownloadList list, DownloadFiles files, HttpClient http, Func<ICoralApi?> api, Action<DownloadSnapshot> show, TimeProvider time)
    {
        _list = list;
        _files = files;
        _transfer = new DownloadTransfer(http, files);
        _server = new DownloadRequests(api);
        _show = show;
        _time = time;
        _started = time.GetTimestamp();
        _snapshot = new DownloadSnapshot(list, null);
        _loop = new WorkLoop("Downloads", Round, failed: () => WakeIn(DownloadStore.LocationRetry));
        _timer = time.CreateTimer(_ => _loop.Post(Nothing), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _loop.Post(Nothing); // the first round reads the folder, and goes on with files that still have to be deleted
        _loop.Start();
    }

    private static Task Nothing() => Task.CompletedTask;
    private void WakeIn(TimeSpan wait) => _timer.Change(wait, Timeout.InfiniteTimeSpan);

    private TimeSpan Now => _time.GetElapsedTime(_started);

    // MARK: A round

    private void Read() => _list.Seen(_files.Names(_list.Location), _list.MovingFrom.ToDictionary(f => f, _files.Names));

    private void Round()
    {
        var now = Now;
        Read();
        foreach (var file in _list.Unsized) _list.Sized(file, _files.Length(file));
        _space = _files.Space(_list.Location);

        // Stopped, removed or cleared: its end comes as a message, and only then the next job starts.
        if (_running is { Job: FetchJob fetch } running && !_list.Wants(fetch)) running.Stop.Cancel();
        var next = _running is null ? _list.Next(now, _server.Server) : null;
        // A move that couldn't be written down first doesn't start.
        if (_list.Unsaved && Save() is { } problem && next is MoveJob move)
        {
            _list.Moved(move, new MoveResult(problem), now);
            next = null;
        }
        if (next is not null) Start(next);
        Ask(now);
        Show();

        if (_problem != _list.LocationProblem)
        {
            _problem = _list.LocationProblem;
            if (_problem is not null) Console.Error.WriteLine($"[Downloads] can't save to {_list.Location}: {_problem}");
        }
        // A millisecond late: a timer can fire a little early, and the round would only set it again.
        WakeIn(_list.WakeAt(now) is { } at ? at - now + TimeSpan.FromMilliseconds(1) : Timeout.InfiniteTimeSpan);
    }

    /// <summary>Asks the server what the list wants to know. The answers come back as messages.</summary>
    private void Ask(TimeSpan now)
    {
        if (_server.Server is null) return;
        while (_list.NextPlan(now) is { } plan)
            _server.Plan(plan.Item, job => _loop.Do(() => _list.Planned(plan, job)), () => _loop.Do(() => _list.NotPlanned(plan)));
        if (_askingTexts || _list.NextText() is not { } item) return;
        _askingTexts = true;
        _server.Texts(item, (texts, away) => _loop.Do(() =>
        {
            _askingTexts = false;
            if (texts is not null) _list.Texts(item, texts);
            if (away) _list.NoTexts();
        }));
    }

    /// <returns>Why the list couldn't be saved, or null.</returns>
    private string? Save()
    {
        var problem = _files.Save(_list.Index);
        _list.Unsaved = problem is not null;
        return problem;
    }

    private void Show() => _show(_snapshot = new DownloadSnapshot(_list, _space) { Running = _track });

    /// <summary>Coral closes: waits a moment for the commands already sent, so the last one is saved.</summary>
    public void Close(TimeSpan limit) => _loop.Do(() => { }).Wait(limit);

    // MARK: Jobs

    private void Start(DownloadJob job)
    {
        var stop = new CancellationTokenSource();
        var running = _running = new RunningJob(job, stop, Task.Run(() => job switch
        {
            FetchJob fetch => Fetch(fetch, stop.Token),
            DeleteJob delete => Task.FromResult(Delete(delete, stop.Token)),
            CheckJob check => Task.FromResult(Check(check)),
            MoveJob move => Move(move, stop.Token),
            _ => throw new InvalidOperationException($"{job}"),
        }));
        running.End.ContinueWith(_ => _loop.Post(() => Finish(running)), TaskScheduler.Default).Forget();
    }

    /// <summary>Waits for the job's end and tells the list. Once: a command has waited for it already when its message comes.</summary>
    private async Task Finish(RunningJob running)
    {
        if (!ReferenceEquals(_running, running)) return;
        var end = await running.End;
        _running = null;
        _track = null;
        running.Stop.Dispose();
        end();
    }

    private async Task<Action> Fetch(FetchJob job, CancellationToken stop)
    {
        FetchResult result;
        try
        {
            result = await _transfer.Run(job, p => _loop.Post(() =>
            {
                Progressed(job, p);
                return Task.CompletedTask;
            }, andRound: false), stop); // so the folder isn't read, and nothing starts
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Downloads] {job.Entry.Track.Title}: {e}");
            result = new FetchResult.Threw();
        }
        return () =>
        {
            if (_list.Fetched(job, result, Now) is { } unwanted) DeleteNow([unwanted]);
        };
    }

    private void Progressed(FetchJob job, TransferProgress progress)
    {
        if (!ReferenceEquals(_list.Fetching, job)) return;
        _track = new RunningTrack(job.TrackId, job.Entry.Size, progress.Written, progress.Speed);
        // It got past the check of the folder.
        if (_list.Folder(null)) Show();
        else _show(_snapshot = _snapshot with { Running = _track });
    }

    /// <summary>
    /// Deletes what has to go. A file that can't be deleted (in use, no permission, a drive that is away) keeps its place in
    /// the list and is tried again later; the others don't wait for it.
    /// </summary>
    private Action Delete(DeleteJob job, CancellationToken stop)
    {
        List<string> gone = [];
        foreach (var file in job.Files.TakeWhile(_ => !stop.IsCancellationRequested))
            if (_files.Remove(file) is not { } problem) gone.Add(file);
            else if (job.Logs) Console.Error.WriteLine($"[Downloads] deleting {file} later: {problem}");
        return () =>
        {
            _list.Deleted(gone, Now);
            if (_list.Unsaved && Save() is not null) _list.NotFreed(gone, Now);
        };
    }

    private Action Check(CheckJob job)
    {
        var check = _files.Check(job.From, job.To);
        return () => _list.Checked(job.From, check, Now);
    }

    private async Task<Action> Move(MoveJob job, CancellationToken stop)
    {
        var result = await DownloadMove.Run(job, _files, stop);
        if (result.Problem is { } problem) Console.Error.WriteLine($"[Downloads] moving {job.From} later: {problem}");
        else if (result.Leftover is { } left) Console.Error.WriteLine($"[Downloads] deleting {left} later");
        return () => _list.Moved(job, result, Now);
    }

    /// <summary>Ends the file being moved, so a command knows where each file is.</summary>
    private async Task StopMove()
    {
        if (_running is { Job: MoveJob or CheckJob } running)
        {
            running.Stop.Cancel();
            await Finish(running);
        }
        Read();
    }

    // MARK: Commands. The task ends once the change is saved and shown.

    /// <summary>Reads the folder and the free space again.</summary>
    public Task Look() => _loop.Do(() => { });

    public Task Download(DownloadItem item) => _loop.Do(() => _list.Download(item, Now));

    public Task Stop(string key) => _loop.Do(() => _server.Cancel(_list.Stop(key)));

    public Task Remove(string key) => _loop.Do(() => Removed(() => [_list.Remove(key)]));

    public Task RemoveTrack(Guid trackId) => _loop.Do(() => Removed(() => [_list.RemoveTrack(trackId)]));

    public Task RemoveAll() => _loop.Do(() => Removed(() => _list.Items.Select(i => _list.Remove(i.Key)).ToList()));

    /// <summary>
    /// Shows the list without them, then deletes the files. The round saves the list after that, with the files that couldn't
    /// be deleted.
    /// </summary>
    private async Task<bool> Removed(Func<IReadOnlyList<Removal>> remove)
    {
        if (_list.MovingFrom.Count > 0) await StopMove();
        var removals = remove();
        Show();
        foreach (var removal in removals) _server.Cancel(removal.JobId);
        // The file that downloads now ends first, so it can't land after the delete.
        if (_running is { Job: FetchJob fetch } running && !_list.Wants(fetch))
        {
            running.Stop.Cancel();
            await Finish(running);
        }
        DeleteNow(removals.SelectMany(r => r.Files));
        return true;
    }

    /// <summary>Deletes files. One that can't be deleted yet goes later.</summary>
    private void DeleteNow(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            if (_files.Remove(file) is not { } problem) continue;
            Console.Error.WriteLine($"[Downloads] couldn't delete {file}: {problem}");
            _list.Delete([file], Now);
        }
    }

    public Task Resume() => _loop.Do(() => _list.Resume(Now));

    public Task SetOffline(bool offline) => _loop.Do(() =>
    {
        _list.Offline = offline;
        if (!offline) _list.Resume(Now);
    });

    public Task Own(Func<DownloadOwner?, DownloadOwner?> owner) => _loop.Do(() =>
    {
        if (owner(_list.Owner) is { } own) _list.Own(own);
    });

    /// <returns>Why the last account's downloads are still here, or null.</returns>
    public Task<string?> SignedIn(DownloadOwner owner) => _loop.Do(async () =>
    {
        if (_list.IsOther(owner)) return (await ClearNow(owner)).Problem;
        _list.Own(owner);
        return null;
    });

    public Task<ClearResult> Clear(DownloadOwner? next) => _loop.Do(() => ClearNow(next));

    private async Task<ClearResult> ClearNow(DownloadOwner? next)
    {
        await StopMove();
        var before = _list.Index;
        _list.Clear(next);
        // Written down first: files that no saved list names would stay on the disk for good after a restart.
        if (Save() is { } problem && before.Items.Count > 0)
        {
            _list.Restore(before);
            return new ClearResult(problem, Task.CompletedTask);
        }
        _list.Cleared(Now);
        return new ClearResult(null, _list.Offline ? Task.CompletedTask : _server.CancelAll(before.Items));
    }

    /// <summary>Whether the folder takes files.</summary>
    public Task<bool> CheckLocation() => _loop.Do(() =>
    {
        // A folder that held downloads and is gone (the default too) isn't made again, empty: it says so.
        var problem = _files.Unwritable(_list.Location, create: !_list.HoldsDownloads);
        _list.Folder(problem);
        if (problem is null) _list.Woken();
        return problem is null;
    });

    /// <summary>Uses another folder. The files on the disk move there one by one after this.</summary>
    /// <returns>Why the folder can't be used (nothing changes then), or null.</returns>
    public Task<string?> MoveTo(string folder) => _loop.Do(async () =>
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        _list.Refused = null;
        if (folder == Path.TrimEndingDirectorySeparator(Path.GetFullPath(_list.Location))) return null;
        var problem = _files.Unwritable(folder);
        if (problem is null)
        {
            await StopMove();
            // Before the change deletes a copy: when both paths are one folder, it is the only file.
            foreach (var from in _list.Unchecked) _list.Checked(from, _files.Check(from, _list.Location), Now);
            var before = _list.Index;
            _list.Change(folder, Now);
            problem = Save();
            if (problem is null) return null;
            _list.Restore(before);
        }
        Console.Error.WriteLine($"[Downloads] can't use {folder}: {problem}");
        _list.Refused = folder;
        return problem;
    });
}
