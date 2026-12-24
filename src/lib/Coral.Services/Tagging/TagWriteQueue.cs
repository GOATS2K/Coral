using System.Threading.Channels;

namespace Coral.Services.Tagging;

/// <summary>
/// The one queue for everything that changes music files: tag writes, renames, covers, waiting writes and undo. One
/// worker (TagWriteWorker in the server) runs them in turn, so two changes never touch one file at once.
/// </summary>
public class TagWriteQueue
{
    private readonly Channel<Func<CancellationToken, Task>> _work =
        Channel.CreateUnbounded<Func<CancellationToken, Task>>(new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<Func<CancellationToken, Task>> Reader => _work.Reader;

    /// <summary>Runs the work in turn and returns its result.</summary>
    public async Task<T> Run<T>(Func<CancellationToken, Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _work.Writer.WriteAsync(async cancellationToken =>
        {
            try
            {
                done.SetResult(await work(cancellationToken));
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        return await done.Task;
    }

    /// <summary>Queues work nobody waits for (waiting writes when a file is free).</summary>
    public void Post(Func<CancellationToken, Task> work) => _work.Writer.TryWrite(work);
}
