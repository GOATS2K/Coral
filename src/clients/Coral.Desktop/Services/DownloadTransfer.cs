using System.Diagnostics;

namespace Coral.Desktop.Services;

/// <summary>How far the running file is.</summary>
/// <param name="Speed">Bytes per second, averaged over the file; 0 until there is one.</param>
internal sealed record TransferProgress(long Written, double Speed);

/// <summary>Brings one file from its link to its place. It says how that ended and never changes the list.</summary>
internal sealed class DownloadTransfer(HttpClient http, DownloadFiles files)
{
    /// <summary>How often the progress is told, after the start and the first bytes.</summary>
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(250);

    /// <param name="progress">Told once the folder takes files, then as bytes come.</param>
    public async Task<FetchResult> Run(FetchJob job, Action<TransferProgress> progress, CancellationToken stop)
    {
        // An unplugged drive or a folder Coral can't write: it waits, and nothing is marked failed.
        if (files.Unwritable(job.Folder, create: job.MakesFolder) is { } away) return new FetchResult.FolderAway(away);
        var clock = Stopwatch.StartNew();
        try
        {
            progress(new TransferProgress(0, 0));
            using var response = await http.GetAsync(job.Url, HttpCompletionOption.ResponseHeadersRead, stop);
            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                Console.Error.WriteLine($"[Downloads] {job.Entry.Track.Title}: HTTP {code}");
                return DownloadList.IsRefused(code) ? new FetchResult.Refused(code) : new FetchResult.Failed($"HTTP {code}", Code: code);
            }
            await using (var body = await response.Content.ReadAsStreamAsync(stop))
            await using (var file = files.Create(job.Part))
                await Copy(body, file, clock, progress, stop);
            if (job.Entry.FileModifiedAt is { } at) files.SetTime(job.Part, at.UtcDateTime);
            files.Move(job.Part, job.File);
            Console.Error.WriteLine($"[Downloads] saved {Path.GetFileName(job.File)}");
            return new FetchResult.Saved(files.Length(job.File));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return Cleaned(new FetchResult.Stopped());
        }
        catch (HttpRequestException e)
        {
            // Offline, or the server went away: try again when it's back.
            Console.Error.WriteLine($"[Downloads] {job.Entry.Track.Title}: {e.Message}");
            return Cleaned(new FetchResult.ServerAway());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Downloads] {job.Entry.Track.Title}: {e.Message}");
            var result = Cleaned(new FetchResult.Failed(e.Message, e is IOException io && VelopackUpdater.IsDiskFull(io)));
            // The folder went away mid-download: wait for it, rather than failing the track.
            return files.Unwritable(job.Folder, create: job.MakesFolder) is { } gone
                ? new FetchResult.FolderAway(gone) { Leftover = result.Leftover } : result;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Downloads] {job.Entry.Track.Title}: {e}");
            return Cleaned(new FetchResult.Threw());
        }

        FetchResult Cleaned(FetchResult result)
        {
            if (files.Remove(job.Part) is not { } problem) return result;
            Console.Error.WriteLine($"[Downloads] couldn't delete {job.Part}: {problem}");
            return result with { Leftover = job.Part };
        }
    }

    private static async Task Copy(Stream body, Stream file, Stopwatch clock, Action<TransferProgress> progress, CancellationToken stop)
    {
        TimeSpan? told = null;
        long written = 0;
        var buffer = new byte[81920];
        int n;
        while ((n = await body.ReadAsync(buffer, stop)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, n), stop);
            written += n;
            var now = clock.Elapsed;
            if (told is { } last && now - last < Tick) continue;
            told = now;
            progress(new TransferProgress(written, now.TotalSeconds > 0.5 ? written / now.TotalSeconds : 0));
        }
    }
}
