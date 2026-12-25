using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>
/// The questions to the server about downloads: a plan with the links, search texts, and cancelling a job. They run beside
/// the worker's loop, any number at once, and hand their answers back to it.
/// </summary>
/// <param name="current">The server of the signed-in user; null while there is none with downloads.</param>
internal sealed class DownloadRequests(Func<ICoralApi?> current)
{
    /// <summary>Requests that make a job on the server. Sign out waits for them, to cancel the job.</summary>
    private readonly List<Task> _asking = [];

    /// <summary>The server's address; null while nobody is signed in to one with downloads.</summary>
    public Uri? Server => current()?.Base;

    private void Ask(Func<ICoralApi, Task> request)
    {
        if (current() is not { } api) return;
        _asking.RemoveAll(t => t.IsCompleted);
        _asking.Add(Task.Run(() => request(api)));
    }

    /// <param name="planned">False: nobody waits for the plan any more (removed, or signed out), and its job is cancelled.</param>
    public void Plan(DownloadItem item, Func<SyncJobDto, Task<bool>> planned, Func<Task> failed) => Ask(async api =>
    {
        SyncJobDto job;
        try { job = await api.Sync(item.Scope, item.ScopeId, item.Quality); }
        catch (Exception e)
        {
            Log($"planning {item.Title} failed", e);
            await failed();
            return;
        }
        if (!await planned(job)) await Cancel(api, job.Id);
    });

    /// <summary>
    /// The search texts of a download from before they were saved. A job at original quality plans the tracks without
    /// transcoding, and goes again.
    /// </summary>
    /// <param name="answered">The texts by track, or null; and whether the server is away.</param>
    public void Texts(DownloadItem item, Func<IReadOnlyDictionary<Guid, string>?, bool, Task> answered) => Ask(async api =>
    {
        Dictionary<Guid, string>? texts = null;
        var away = false;
        try
        {
            var job = await api.Sync(item.Scope, item.ScopeId, "original");
            await Cancel(api, job.Id);
            texts = job.Tracks.GroupBy(t => t.Track.Id).ToDictionary(g => g.Key, g => g.Last().SearchText);
        }
        catch (Exception e)
        {
            Log($"search texts of {item.Title}", e);
            away = e is CoralApiException { Unreachable: true };
        }
        await answered(texts, away);
    });

    public void Cancel(Guid? job)
    {
        if (job is { } id && current() is { } api) Cancel(api, id).Forget();
    }

    /// <summary>Ends when these jobs are cancelled, also one that is still being made.</summary>
    public Task CancelAll(IEnumerable<DownloadItem> items) => current() is not { } api ? Task.CompletedTask
        : Task.WhenAll(items.Select(i => i.JobId).OfType<Guid>().Select(job => Cancel(api, job)).Concat(_asking).ToList());

    private static Task Cancel(ICoralApi api, Guid job) => Task.Run(async () =>
    {
        try { await api.CancelSync(job); }
        catch (Exception e) { Log("cancelling a job", e); }
    });

    /// <summary>What the API says goes in one line; anything else with where it came from.</summary>
    private static void Log(string what, Exception e) => Console.Error.WriteLine($"[Downloads] {what}: {(e is CoralApiException ? e.Message : e)}");
}
