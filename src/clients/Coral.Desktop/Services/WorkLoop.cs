using System.Threading.Channels;

namespace Coral.Desktop.Services;

/// <summary>
/// Runs what it is sent one after the other on background threads, so what it works on has one owner and needs no lock.
/// After each message it runs <paramref name="round"/>, and then waits for the next one. Nothing a message or a round throws
/// ends it.
/// </summary>
/// <param name="failed">A round threw.</param>
internal sealed class WorkLoop(string name, Action round, Action failed)
{
    /// <param name="Done">Tells the one who sent it, after the round. Null: nobody waits.</param>
    private sealed record Message(Func<Task> Run, bool Round, Action? Done = null);

    private readonly Channel<Message> _inbox = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true });

    public void Start() => Task.Run(async () =>
    {
        await foreach (var message in _inbox.Reader.ReadAllAsync())
        {
            try { await message.Run(); }
            catch (Exception e) { Console.Error.WriteLine($"[{name}] {e}"); }
            try
            {
                if (message.Round) round();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"[{name}] {e}");
                failed();
            }
            message.Done?.Invoke();
        }
    }).Forget($"the {name} loop");

    /// <summary>Sends work nobody waits for.</summary>
    /// <param name="andRound">False: no round follows it.</param>
    public void Post(Func<Task> work, bool andRound = true) => _inbox.Writer.TryWrite(new Message(work, andRound));

    /// <summary>Sends work and waits for it and its round. What the work throws comes out here.</summary>
    public Task<T> Do<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action finish = done.SetCanceled;
        _inbox.Writer.TryWrite(new Message(async () =>
        {
            try
            {
                var result = await work();
                finish = () => done.SetResult(result);
            }
            catch (Exception e)
            {
                finish = () => done.SetException(e);
                throw;
            }
        }, Round: true, () => finish()));
        return done.Task;
    }

    public Task<T> Do<T>(Func<T> work) => Do(() => Task.FromResult(work()));

    public Task Do(Action work) => Do(() =>
    {
        work();
        return true;
    });
}
