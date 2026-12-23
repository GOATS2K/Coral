namespace Coral.Inference;

/// <summary>
/// Counts the calls that are inside a model, so it is freed only when the last one has left. ONNX Runtime doesn't check:
/// a session freed during a call takes the process down.
/// </summary>
internal sealed class RunGate
{
    /// <summary>The calls inside, and one more that keeps the count above zero until <see cref="Close"/>.</summary>
    private readonly CountdownEvent _inside = new(1);

    /// <summary>The count alone would still let calls in while others are inside, and a second Close would count one too many.</summary>
    private bool _closed;

    /// <summary>Runs <paramref name="call"/>, which <see cref="Close"/> then waits for.</summary>
    /// <exception cref="ObjectDisposedException">The gate is closed.</exception>
    public void Run(Action call)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _closed) || !_inside.TryAddCount(), this);
        try
        {
            call();
        }
        finally
        {
            _inside.Signal();
        }
    }

    /// <summary>Lets no new call in and waits for the ones inside. Can be called again.</summary>
    public void Close()
    {
        if (!Interlocked.Exchange(ref _closed, true)) _inside.Signal();
        _inside.Wait();
    }
}
