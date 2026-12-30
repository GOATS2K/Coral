using System.Globalization;
using System.Text.RegularExpressions;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>Why the files of a drag couldn't be had, as the toast says it.</summary>
internal sealed class DragFilesException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A track's original among the downloads.</summary>
/// <param name="Planned">What the server said about the file: its name, size and time. Empty when the download is from before they were saved.</param>
internal sealed record LocalOriginal(string Path, IReadOnlyList<DownloadEntry> Planned);

/// <summary>
/// The files another app gets when tracks of a server on another computer are dragged into it: the originals, whole, with
/// their real names, in &lt;Location&gt;/&lt;Artist&gt; - &lt;Album&gt;. A file there or a download is used again while it is the server's
/// file (<see cref="FileVersion"/>), else it is fetched. Coral never deletes them: an Ableton set can point at one.
/// Use it on the window's thread, which owns the running fetches. The disk is used on other threads.
/// </summary>
internal sealed partial class DragFiles(DownloadStore downloads, DownloadFiles files, HttpClient http)
{
    /// <summary>One track on its way, for every drag that wants it.</summary>
    private sealed class Running
    {
        public readonly CancellationTokenSource Stop = new();
        public Task<string?> File = Task.FromResult<string?>(null);
        /// <summary>The part on the disk: closing Coral waits for it.</summary>
        public Task OnDisk = Task.CompletedTask;
        public int Drags;
        public event Action<double>? Progress;
        public void Tell(double fraction) => Progress?.Invoke(fraction);
    }

    /// <summary>
    /// The size and time of a file. The size alone doesn't change when a tag edit fits in the file's padding. Coral gives a
    /// saved original the server's time.
    /// </summary>
    private sealed record FileVersion(long Size, DateTime Utc)
    {
        // exFAT stores times in steps of 2 seconds
        private static readonly TimeSpan Step = TimeSpan.FromSeconds(2);

        public static FileVersion? Of(string path) => new FileInfo(path) is { Exists: true } f ? new(f.Length, f.LastWriteTimeUtc) : null;
        public bool IsOf(string path) => Of(path) is { } there && there.Size == Size && (there.Utc - Utc).Duration() <= Step;
    }

    private readonly Dictionary<Guid, Running> _running = [];
    private readonly DownloadTransfer _transfer = new(http, files);

    /// <summary>The tracks' files, in the tracks' order, without those the server no longer has.</summary>
    /// <param name="progress">All of them together, 0 to 1.</param>
    /// <exception cref="DragFilesException">Any other reason one couldn't be had.</exception>
    /// <exception cref="CoralApiException">The server is away.</exception>
    public async Task<IReadOnlyList<string>> Get(ICoralApi api, IReadOnlyList<SimpleTrackDto> tracks, Action<double> progress, CancellationToken stop)
    {
        List<string> paths = [];
        for (var i = 0; i < tracks.Count; i++)
        {
            var before = i;
            if (await One(api, tracks[i], f => progress((before + f) / tracks.Count), stop) is { } path && !paths.Contains(path)) paths.Add(path);
            progress((i + 1d) / tracks.Count);
        }
        return paths;
    }

    /// <summary>Stops every fetch and deletes the half files: the library closes.</summary>
    public void Stop()
    {
        foreach (var run in _running.Values.ToList()) run.Stop.Cancel();
    }

    /// <summary>Coral closes: waits a moment for the half files to go.</summary>
    public void Close(TimeSpan limit)
    {
        var onDisk = _running.Values.Select(r => r.OnDisk).ToArray();
        Stop();
        // Can't fail: each ends as cancelled, which is what was asked for.
        Task.WhenAll(onDisk).ContinueWith(_ => { }, TaskScheduler.Default).Wait(limit);
    }

    private async Task<string?> One(ICoralApi api, SimpleTrackDto track, Action<double> progress, CancellationToken stop)
    {
        // The last drag of it was given up a moment ago: its half file goes first
        while (_running.GetValueOrDefault(track.Id) is { Stop.IsCancellationRequested: true } ending)
            await ((Task)ending.File).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        stop.ThrowIfCancellationRequested();
        if (!_running.TryGetValue(track.Id, out var run))
        {
            _running[track.Id] = run = new Running();
            run.File = Run(run);
            // A drag that was given up no longer waits for it, and a failure is still logged
            run.File.Forget();
        }
        run.Drags++;
        run.Progress += progress;
        try { return await run.File.WaitAsync(stop); }
        finally
        {
            run.Progress -= progress;
            if (--run.Drags == 0) run.Stop.Cancel();
        }

        async Task<string?> Run(Running mine)
        {
            try { return await Save(api, track, mine); }
            finally { _running.Remove(track.Id); }
        }
    }

    /// <summary>The track's file, there already or saved now; null when the server no longer has it.</summary>
    private async Task<string?> Save(ICoralApi api, SimpleTrackDto track, Running run)
    {
        var stop = run.Stop.Token;
        var original = downloads.Original(track.Id);
        TrackFileInfoDto? server = null;
        try { server = await api.TrackFileNow(track.Id, stop); }
        catch (CoralApiException e) when (e.Status == System.Net.HttpStatusCode.NotFound)
        {
            Guard.Log($"file of track {track.Id}", e);
            return null;
        }
        // Offline a download is given when it is the file the server spoke of then
        catch (CoralApiException e) when (e.Unreachable && original is { Planned.Count: > 0 }) { Guard.Log($"file of track {track.Id}", e); }
        var writable = await downloads.CheckLocation();
        var place = Path.Combine(downloads.Location, FolderOf(track));
        IProgress<double> progress = new Progress<double>(run.Tell);
        var onDisk = Task.Run(() => OnDisk(api, track, server, original, place, writable, progress, stop), stop);
        run.OnDisk = onDisk;
        try { return await onDisk; }
        catch (IOException e) when (VelopackUpdater.IsDiskFull(e)) { throw NoSpace(e); }
        catch (UnauthorizedAccessException e) { throw NoFolder(e); }
        catch (IOException e) { throw Stopped(e); }
    }

    private async Task<string?> OnDisk(ICoralApi api, SimpleTrackDto track, TrackFileInfoDto? server, LocalOriginal? original, string place, bool writable,
        IProgress<double> progress, CancellationToken stop)
    {
        var planned = server is not null ? null : original!.Planned.FirstOrDefault(e =>
                FileVersion.Of(original.Path) is { } there && new FileVersion(e.Size ?? there.Size, e.FileModifiedAt!.Value.UtcDateTime).IsOf(original.Path))
            ?? throw Away("The download is not the original.");
        var name = LocalName(server?.FileName ?? planned!.FileName!, OperatingSystem.IsWindows());
        // Null: the server can't say, so nothing is used again
        var wanted = server is null ? FileVersion.Of(original!.Path)
            : server.ModifiedAt is { } at ? new FileVersion(server.SizeInBytes, at.UtcDateTime) : null;
        if (There() is { } there) return there;
        if (!writable) throw NoFolder();

        var folder = Path.GetDirectoryName(Free())!;
        var isNew = !Directory.Exists(folder);
        // A name Coral gives (DownloadFiles.Delete) until the file is whole
        var saved = Path.Combine(folder, $"{track.Id}.audio");
        var done = false;
        try
        {
            if (original is not null && wanted?.IsOf(original.Path) == true && await Copied(original.Path)) { }
            else if (server is null) throw Stopped();
            else if (!await Fetched(server)) return null;
            // Another track can have taken the name meanwhile
            var file = Free();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Move(saved, file, overwrite: false);
            done = true;
            return file;
        }
        finally
        {
            if (!done)
            {
                files.Remove(DownloadList.PartOf(saved));
                files.Remove(saved);
                if (isNew) RemoveEmpty(folder);
            }
        }

        // The folder, then "<folder> (2)" and on: a file there is never written over
        IEnumerable<string> Places() => Enumerable.Range(1, int.MaxValue).Select(n => Path.Combine(n == 1 ? place : $"{place} ({n})", name));
        string? There() => wanted is null ? null : Places().TakeWhile(Path.Exists).FirstOrDefault(wanted.IsOf);
        string Free() => Places().First(p => !Path.Exists(p));

        async Task<bool> Copied(string from)
        {
            var part = DownloadList.PartOf(saved);
            Directory.CreateDirectory(folder);
            try
            {
                await files.Copy(from, part, stop);
                files.Move(part, saved);
                return true;
            }
            // Removed or moved a moment ago: the server has it too
            catch (IOException e) when (server is not null && !VelopackUpdater.IsDiskFull(e))
            {
                Guard.Log($"copy of {from}", e);
                return false;
            }
        }

        async Task<bool> Fetched(TrackFileInfoDto info)
        {
            var link = await api.Stream(track.Id, "original", "original", stop);
            if (link.Transcoded || DownloadList.UrlOf(api.Base, link.Link) is not { } url) throw Stopped();
            var job = new FetchJob("", new DownloadEntry(track, FileModifiedAt: info.ModifiedAt), url, saved, MakesFolder: true);
            var result = await _transfer.Run(job, p => progress.Report(info.SizeInBytes > 0 ? Math.Min(1, (double)p.Written / info.SizeInBytes) : 0), stop);
            return result switch
            {
                FetchResult.Saved => true,
                FetchResult.Refused { Code: 404 or 410 } => false,
                // The server knows the track, and its file is gone from the disk
                FetchResult.Failed { Code: not null } when info.ModifiedAt is null => false,
                FetchResult.Stopped => throw new OperationCanceledException(stop),
                FetchResult.ServerAway => throw Away("The file's link did not answer."),
                FetchResult.FolderAway => throw NoFolder(),
                FetchResult.Failed { NoSpace: true } => throw NoSpace(),
                _ => throw Stopped(),
            };
        }
    }

    private static CoralApiException Away(string why) => CoralApiException.UnreachableServer(new HttpRequestException(why));
    private static DragFilesException NoSpace(Exception? e = null) => new("This computer is out of space.", e);
    private static DragFilesException NoFolder(Exception? e = null) => new("Coral can’t save to the download folder.", e);
    internal const string StoppedText = "The download stopped. Try again.";
    private static DragFilesException Stopped(Exception? e = null) => new(StoppedText, e);

    private static void RemoveEmpty(string folder)
    {
        if (!Directory.Exists(folder)) return; // never made
        try { Directory.Delete(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Guard.Log($"empty folder {folder}", e); }
    }

    // MARK: Names

    private static string FolderOf(SimpleTrackDto track)
    {
        var artist = track.Artists.FirstOrDefault(a => a.Role == ArtistRole.Main)?.Name;
        var windows = OperatingSystem.IsWindows();
        // A slash is part of the name here: AC/DC
        return LocalName($"{Short(artist ?? "Unknown Artist")} - {Short(track.Album.Name)}".Replace('/', '_'), windows);

        // Windows apps take paths up to 260 letters
        static string Short(string name) => new StringInfo(name) is { LengthInTextElements: > 60 } text ? text.SubstringByTextElements(0, 60).Trim() : name;
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedName();

    /// <summary>The server's name of the file as this system can store it. Only a name: a path in it is cut off.</summary>
    internal static string LocalName(string name, bool windows)
    {
        name = name[(name.LastIndexOf('/') + 1)..];
        name = string.Concat(name.Select(c => char.IsControl(c) || windows && @"<>:""\|?*".Contains(c) ? '_' : c));
        if (windows && name.Length > 0 && name[^1] is '.' or ' ') name = name[..^1] + '_';
        if (windows && ReservedName().IsMatch(name)) name = '_' + name;
        return name is "" or "." or ".." ? "_" : name;
    }
}
